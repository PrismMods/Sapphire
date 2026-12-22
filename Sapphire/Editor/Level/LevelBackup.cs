using System;
using System.IO;
using System.Linq;

namespace Sapphire
{
    /* File menu backups: the open level as it stands in the editor, unsaved edits included
       (levelData.Encode, the same text the game's own backup.adofai gets), either the .adofai
       alone or the whole level folder. Lands in <mod folder>/Backups unless Settings.BackupDir
       says otherwise. */
    internal static class LevelBackup
    {
        internal static string DefaultDir => Path.Combine(MainClass.ModPath ?? "", "Backups");

        internal static string Dir
        {
            get
            {
                string d = MainClass.Settings?.BackupDir;
                return string.IsNullOrEmpty(d) ? DefaultDir : d;
            }
        }

        internal static void Create(bool allFiles)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            string src = ADOBase.levelPath;
            bool saved = !string.IsNullOrEmpty(src) && File.Exists(src);
            if (allFiles && !saved) { Notify(ed, Loc.T("Save the level first: an unsaved level has no folder to copy.")); return; }
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            string dest;
            try
            {
                string data = ed.levelData.Encode();
                if (allFiles)
                {
                    string srcDir = Path.GetDirectoryName(src);
                    dest = Path.Combine(Dir, Path.GetFileName(srcDir) + "_" + stamp);
                    // A location inside the level folder would copy into itself forever.
                    if (IsUnder(dest, srcDir)) { Notify(ed, Loc.T("The backup location is inside the level folder. Pick another.")); return; }
                    CopyDir(srcDir, dest);
                    RDFile.WriteAllText(Path.Combine(dest, Path.GetFileName(src)), data, null);
                }
                else
                {
                    Directory.CreateDirectory(Dir);
                    string name = saved ? Path.GetFileNameWithoutExtension(src) : "Untitled";
                    dest = Path.Combine(Dir, name + "_" + stamp + ".adofai");
                    RDFile.WriteAllText(dest, data, null);
                }
            }
            catch (Exception ex)
            {
                SapphireLog.Log("LevelBackup: " + ex);
                Notify(ed, Loc.T("Backup failed:") + " " + ex.Message);
                return;
            }
            Notify(ed, Loc.T("Backup saved:") + "\n" + dest);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string PickNew() => UnityFileDialog.FileBrowser.PickFolder(Dir, null, null, Loc.T("Backup location"));

        // 2.x ships another dialog library.
        private static string Pick()
        {
            var old = typeof(CameraFilterPack_AAA_SuperComputer).Assembly.GetType("SFB.StandaloneFileBrowser")
                ?.GetMethod("OpenFolderPanel", new[] { typeof(string), typeof(string), typeof(bool) });
            if (old == null) return PickNew();
            return (old.Invoke(null, new object[] { Loc.T("Backup location"), Dir, false }) as string[])?.FirstOrDefault();
        }

        // Native folder picker (the game's own dialog library); cancel keeps the current location.
        internal static void PickDir()
        {
            string picked = null;
            try { picked = Pick(); }
            catch (Exception ex) { SapphireLog.Log("LevelBackup: folder picker failed: " + ex.Message); }
            if (string.IsNullOrEmpty(picked) || MainClass.Settings == null) return;
            MainClass.Settings.BackupDir = Path.GetFullPath(picked) == Path.GetFullPath(DefaultDir) ? "" : picked;
            MainClass.SaveSettings();
        }

        // "Sapphire/Backups" rather than the full path, for the menu's right column.
        internal static string ShortDir()
        {
            string d = Dir.TrimEnd('/', '\\');
            string parent = Path.GetFileName(Path.GetDirectoryName(d) ?? "");
            return string.IsNullOrEmpty(parent) ? d : parent + "/" + Path.GetFileName(d);
        }

        private static bool IsUnder(string path, string dir)
        {
            string p = Path.GetFullPath(path).TrimEnd('/', '\\') + "/";
            string d = Path.GetFullPath(dir).TrimEnd('/', '\\') + "/";
            return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        private static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        private static void Notify(scnEditor ed, string text)
        {
            try { ed.ShowNotificationPopup(text, Loc.T("Create backup"), null); }
            catch (Exception ex) { SapphireLog.Log("LevelBackup: " + text + " (" + ex.Message + ")"); }
        }
    }
}
