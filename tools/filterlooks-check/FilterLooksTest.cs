// Every filter the installed game offers lands under a chip. The names come from the game, never from this repo:
//   G="$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice"
//   mcs -out:$TMPDIR/fl.exe tools/filterlooks-check/FilterLooksTest.cs Sapphire/Editor/Events/FilterLooks.cs
//   monodis --typedef "$(find "$G" -name Assembly-CSharp-firstpass.dll | head -1)" | mono $TMPDIR/fl.exe
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Sapphire;

internal static class FilterLooksTest
{
    private static int Main()
    {
        int bad = 0;
        Action<string, int> want = (n, look) =>
        {
            if (FilterLooks.Of(n) != look) { bad++; Console.WriteLine("FAIL " + n + ": " + FilterLooks.Of(n) + ", not " + look); }
        };
        want("Blur_Focus", FilterLooks.Blur); want("Blur_Bloom", FilterLooks.Light);
        want("TV_VHS", FilterLooks.Glitch); want("TV_Old_Movie", FilterLooks.Film); want("OldFilm_Cutting1", FilterLooks.Film);
        want("Vision_Aura", FilterLooks.Light); want("Vision_AuraDistortion", FilterLooks.Distort); want("Vision_Warp", FilterLooks.Distort);
        want("Colors_HSV", FilterLooks.Color); want("Color_Noise", FilterLooks.Film);
        want("Pixelisation_Dot", FilterLooks.Pixel); want("NobodyKnows", -1);

        var seen = new HashSet<string>();
        var count = new int[FilterLooks.Names.Length];
        for (string line; (line = Console.ReadLine()) != null;)
        {
            var m = Regex.Match(line, @"CameraFilterPack_(\w+)");
            if (!m.Success) continue;
            string n = m.Groups[1].Value;
            if (n.Contains("Blend2Camera_") || n.Contains("Antialiasing_FXAA") || n.Contains("Colors_Adjust_PreFilters") || !seen.Add(n)) continue;
            int look = FilterLooks.Of(n);
            if (look < 0) { bad++; Console.WriteLine("FAIL no chip for " + n); } else count[look]++;
        }
        for (int i = 0; i < count.Length; i++) Console.WriteLine("  " + FilterLooks.Names[i] + ": " + count[i]);
        if (seen.Count == 0) { bad++; Console.WriteLine("FAIL no filter names on stdin"); }
        Console.WriteLine(bad == 0 ? "ALL PASS (" + seen.Count + " filters)" : bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
