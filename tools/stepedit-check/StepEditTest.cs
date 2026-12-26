// Bulk edit's Step values (MultiEdit.Stepped, on Ramp's Step amounts), run on the built mod outside the game:
//   G="$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice/ADanceOfFireAndIce.app/Contents/Resources/Data/Managed"
//   mcs -nologo -r:"$G/netstandard.dll" -r:"$G/UnityEngine.CoreModule.dll" -out:$TMPDIR/se.exe tools/stepedit-check/StepEditTest.cs && mono $TMPDIR/se.exe Sapphire/bin/Release/Sapphire.dll "$G" lib
// Prints ALL PASS or each failure.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

static class StepEditTest
{
  static int fails;
  static MethodInfo stepped;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static object S(object start, object untyped, string amount, int i, object theirs)
  { return stepped.Invoke(null, new[] { start, untyped, amount, i, theirs }); }

  static int Main(string[] a)
  {
    AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
      a.Skip(1).Select(d => Path.Combine(d, new AssemblyName(e.Name).Name + ".dll")).Where(File.Exists)
       .Select(Assembly.LoadFrom).FirstOrDefault();
    stepped = Assembly.LoadFrom(a[0]).GetType("Sapphire.MultiEdit").GetMethod("Stepped", BindingFlags.NonPublic | BindingFlags.Static);
    Run();   // apart from Main: Vector2 has to load after the resolver is in
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    return fails == 0 ? 0 : 1;
  }

  static void Run()
  {

    // numbers keep their type; "-" goes down; an int rounds each step
    Check(S(10f, 10f, "15", 0, 99f).Equals(10f) && S(10f, 10f, "15", 3, 99f).Equals(55f), "float up");
    Check(S(10f, 10f, "-2.5", 2, 0f).Equals(5f), "float down");
    Check(S(4, 4, "3", 2, 0).Equals(10) && S(4, 4, "0.5", 3, 0).Equals(6), "int");
    Check(S(1.0, 1.0, "1/4", 2, 0.0).Equals(1.5), "double takes an expression");

    // a position: an axis with nothing to add keeps the event's own, or the start typed for it
    var own = new Vector2(7f, 8f);
    Check(S(new Vector2(1f, 2f), new Vector2(1f, 2f), "10, -5", 2, own).Equals(new Vector2(21f, -8f)), "both axes");
    Check(S(new Vector2(1f, 2f), new Vector2(1f, 2f), "10", 2, own).Equals(new Vector2(21f, 8f)), "x alone keeps own y");
    Check(S(new Vector2(1f, 2f), new Vector2(1f, 2f), "-, 5", 1, own).Equals(new Vector2(7f, 7f)), "y alone keeps own x");
    Check(S(new Vector2(1f, 50f), new Vector2(1f, 2f), "10", 2, own).Equals(new Vector2(21f, 50f)), "typed y is set");
    var unset = (Vector2)S(new Vector2(float.NaN, 2f), new Vector2(float.NaN, 2f), "-, 1", 2, own);
    Check(unset.x == 7f && unset.y == 4f, "unset x stays the event's own");
    Check(S(new Vector2(float.NaN, 2f), new Vector2(float.NaN, 2f), "1, 1", 2, own) == null, "nothing to add to an unset axis");

    // colours: per channel, clamped, the start's shape kept
    Check((string)S("102030", "102030", "101010", 2, "ffffff") == "304050", "hex up");
    Check((string)S("f0f0f0", "f0f0f0", "-800000", 3, "ffffff") == "00f0f0", "hex down clamps");
    Check((string)S("10203040", "10203040", "010101", 1, "") == "11213140", "alpha kept");

    // a tile reference steps its number
    var tile = (Tuple<int, string>)S(Tuple.Create(2, "ThisTile"), null, "3", 2, null);
    Check(tile != null && tile.Item1 == 8 && tile.Item2 == "ThisTile", "tile reference");

    // what doesn't read writes nothing
    Check(S(10f, 10f, "abc", 1, 0f) == null && S("102030", "102030", "12", 1, "") == null && S("a tag", "a tag", "1", 1, "") == null, "unreadable");
  }
}
