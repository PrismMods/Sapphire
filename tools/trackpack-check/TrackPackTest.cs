using System;
using System.Collections.Generic;
using System.Linq;
using Sapphire;

/* mcs -out:$TMPDIR/tp.exe tools/trackpack-check/TrackPackTest.cs Sapphire/Editor/Timeline/TrackPack.cs && mono $TMPDIR/tp.exe
   Random bars: no two on one track overlap or start together, a type's tracks are its own, and
   back-to-back bars share a track. */
static class TrackPackTest
{
    static int Main()
    {
        int bad = 0;
        var rnd = new Random(7);
        for (int round = 0; round < 2000 && bad < 5; round++)
        {
            int n = rnd.Next(0, 40);
            var bars = Enumerable.Range(0, n).Select(_ =>
            {
                float f = rnd.Next(0, 20) / 20f;
                return new { Type = rnd.Next(0, 4), From = f, To = f + (rnd.Next(3) == 0 ? 0f : rnd.Next(0, 6) / 20f) };
            }).OrderBy(b => b.Type).ThenBy(b => b.From).ToList();
            var track = new int[n];
            var firsts = new List<KeyValuePair<int, int>>();
            int count = TrackPack.Pack(bars.Select(b => b.From).ToList(), bars.Select(b => b.To).ToList(),
                bars.Select(b => b.Type).ToList(), track, firsts);
            string why = null;
            for (int i = 0; i < n && why == null; i++)
            {
                if (track[i] < 0 || track[i] >= count) why = "track out of range";
                for (int j = 0; j < i && why == null; j++)
                {
                    if (track[i] != track[j]) continue;
                    if (bars[i].Type != bars[j].Type) why = "two types on one track";
                    else if (bars[i].From == bars[j].From) why = "same start on one track";
                    else if (bars[j].To > bars[i].From + TrackPack.Eps) why = "overlap on one track";
                }
            }
            if (why == null && firsts.Count != bars.Select(b => b.Type).Distinct().Count()) why = "type count";
            if (why == null) continue;
            bad++;
            Console.WriteLine("FAIL round " + round + ": " + why);
        }
        // A chain of tweens, each starting where the last ends, is one track.
        var t2 = new int[3];
        int c2 = TrackPack.Pack(new[] { 0f, 0.25f, 0.5f }, new[] { 0.25f, 0.5f, 0.75f }, new[] { 1, 1, 1 }, t2,
            new List<KeyValuePair<int, int>>());
        if (c2 != 1) { bad++; Console.WriteLine("FAIL chain: " + c2 + " tracks"); }
        Console.WriteLine(bad == 0 ? "ALL PASS" : "FAILED");
        return bad == 0 ? 0 : 1;
    }
}
