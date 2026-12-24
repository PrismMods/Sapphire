// The updater's choice of zip and where it unpacks, for the UMM and the MelonLoader build. Run: tools/updater-check/check.sh
using System; using System.Collections.Generic; using System.IO; using System.IO.Compression; using System.Linq;
using PrismLib.Bootstrap;

namespace Sapphire {
  // What UpdateService uses of the mod.
  class Settings { public bool UpdateIncludePrerelease = true; public string SkippedUpdateTag = ""; }
  static class MainClass { public static PrismModHost Host; public static Settings Settings = new Settings(); public static string ModVersion => Host.Version; public static void SaveSettings() { } }
  static class Loc { public static string T(string s) => s; }
  static class SapphireLog { public static readonly List<string> Lines = new List<string>(); public static void Log(string s) => Lines.Add(s); }

  static class UpdaterTest {
    static int fails = 0;
    static void Check(bool c, string m) { Console.WriteLine((c ? "  ok   " : "  FAIL ") + m); if (!c) fails++; }

    static string Release(string tag, params string[] zips) =>
      "{\"tag_name\":\"" + tag + "\",\"assets\":[" + string.Join(",", zips.Select(z => "{\"name\":\"" + z + "\",\"browser_download_url\":\"" + z + "\"}").ToArray()) + "]}";
    static string Offered(params string[] releases) => UpdateService.Newest("[" + string.Join(",", releases) + "]")?.AssetUrl;

    static void Put(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, text); }
    static string Zip(string dir, params string[] files) {
      string zip = Path.Combine(dir, "t.zip"); File.Delete(zip);
      using (var a = ZipFile.Open(zip, ZipArchiveMode.Create)) foreach (var f in files) using (var w = new StreamWriter(a.CreateEntry(f).Open())) w.Write("new");
      return zip;
    }
    static string Tree(string dir) => string.Join(" ", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
      .Select(f => f.Substring(dir.Length + 1).Replace('\\', '/') + "=" + File.ReadAllText(f)).OrderBy(f => f, StringComparer.Ordinal).ToArray());

    static int Main() {
      string t = Path.Combine(Path.GetTempPath(), "updater-check-" + Guid.NewGuid().ToString("N")), game = Path.Combine(t, "game");
      try {
        var ml = PrismModHost.Melon("Sapphire", "1.0.0-a1", game);
        var umm = PrismModHost.Umm("Sapphire", "1.0.0-a1", Path.Combine(game, "UMMMods", "Sapphire"));
        const string U = "Sapphire-1.0.0-a2.zip", M = "ML-Sapphire-1.0.0-a2.zip";
        foreach (var both in new[] { new[] { M, U }, new[] { U, M } }) {
          MainClass.Host = umm; Check(Offered(Release("v1.0.0-a2", both)) == U, "UMM build takes the UMM zip (" + both[0] + " first)");
          MainClass.Host = ml; Check(Offered(Release("v1.0.0-a2", both)) == M, "ML build takes the ML zip (" + both[0] + " first)");
        }
        Check(Offered(Release("v1.0.0-a2", U)) == null, "ML build: a release with only the UMM zip is no update");
        Check(Offered(Release("v1.0.0-a3", U), Release("v1.0.0-a2", U, M)) == M, "ML build: the newest release that has an ML zip");
        Check(Offered(Release("v1.0.0-a2", "ML-Sapphire.sha256", M.ToUpperInvariant())) == M.ToUpperInvariant(), "only a .zip, in any case");
        Check(Offered(Release("v1.0.0-a1", M)) == null, "the running version is no update");

        Put(Path.Combine(game, "Mods/Sapphire.dll"), "old"); Put(Path.Combine(game, "UserData/Sapphire/Settings.xml"), "mine");
        UpdateService.Unpack(Zip(t, "Mods/Sapphire.dll", "Mods/SapphireFiles/PrismLib.bundle"));
        Check(Tree(game) == "Mods/Sapphire.dll=new Mods/SapphireFiles/PrismLib.bundle=new UserData/Sapphire/Settings.xml=mine", "ML build: unpacks into the game folder, the player's files stay");

        Directory.Delete(game, true); MainClass.Host = umm;
        Put(Path.Combine(game, "UMMMods/Sapphire/Settings.xml"), "mine");
        UpdateService.Unpack(Zip(t, "Sapphire/Sapphire.dll", "../evil.dll"));
        Check(Tree(game) == "UMMMods/Sapphire/Sapphire.dll=new UMMMods/Sapphire/Settings.xml=mine" && SapphireLog.Lines.Count == 1, "UMM build: unpacks beside the other mods, and nothing outside");
      } finally { if (Directory.Exists(t)) Directory.Delete(t, true); }
      Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
      return fails;
    }
  }
}
