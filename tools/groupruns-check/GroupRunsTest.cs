using System;
using System.Collections.Generic;
using System.Linq;
using Sapphire;

/* mcs -out:$TMPDIR/gr.exe tools/groupruns-check/GroupRunsTest.cs Sapphire/Editor/Events/GroupRuns.cs && mono $TMPDIR/gr.exe
   A tile is a string: a letter = an event, upper case = chosen, ( ) = a folder's start and end. */
static class GroupRunsTest
{
    static int _bad;

    static int Kind(char c) { return c == '(' ? GroupRuns.Start : c == ')' ? GroupRuns.End : GroupRuns.Event; }

    static string Wrap(string tile)
    {
        var runs = GroupRuns.Find(tile.Select(Kind).ToList(), i => char.IsUpper(tile[i]));
        string s = tile;
        foreach (var r in Enumerable.Reverse(runs)) s = s.Insert(r.Value + 1, "]").Insert(r.Key, "[");
        return s;
    }

    static void Is(string tile, string want)
    {
        string got = Wrap(tile);
        bool ok = got == want;
        if (!ok) _bad++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + tile + " -> " + got + (ok ? "" : ", expected " + want));
    }

    // Whatever the tile: same order, folders whole, exactly the chosen events inside.
    static string Broken(string tile)
    {
        string got = Wrap(tile);
        if (got.Replace("[", "").Replace("]", "") != tile) return "order";
        var stack = new Stack<char>();
        foreach (char c in got)
        {
            if (c == '(' || c == '[') stack.Push(c);
            else if (c == ']') { if (stack.Count == 0 || stack.Pop() != '[') return "a run cuts a folder"; }
            else if (c == ')') { if (stack.Count > 0 && stack.Pop() != '(') return "a folder cuts a run"; }
            else if (char.IsUpper(c) != stack.Contains('[')) return "membership of " + c;
        }
        return stack.Contains('[') ? "an open run" : null;
    }

    static int Main()
    {
        Is("", "");
        Is("abc", "abc");
        Is("aBCd", "a[BC]d");
        Is("AbC", "[A]b[C]");
        Is("A(BC)D", "[A(BC)D]");
        Is("A(Bc)D", "[A]([B]c)[D]");
        Is("(ABC)", "[(ABC)]");
        Is("A()B", "[A()B]");
        Is("A()b", "[A]()b");
        Is("A(BC", "[A]([BC]");
        Is("A)B", "[A])[B]");
        Is("a((BC)d)E", "a([(BC)]d)[E]");

        var rnd = new Random(7);
        const string pick = "aaAAA(()))";
        int n = 0;
        for (int i = 0; i < 200000; i++)
        {
            var t = new string(Enumerable.Range(0, rnd.Next(0, 13)).Select(_ => pick[rnd.Next(pick.Length)]).ToArray());
            string why = Broken(t);
            if (why == null) { n++; continue; }
            Console.WriteLine("FAIL random " + t + " -> " + Wrap(t) + ": " + why);
            if (++_bad > 5) break;
        }
        Console.WriteLine((_bad == 0 ? "PASS " : "FAIL ") + n + " random tiles");
        Console.WriteLine(_bad == 0 ? "ALL PASS" : "FAILED");
        return _bad == 0 ? 0 : 1;
    }
}
