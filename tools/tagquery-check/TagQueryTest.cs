// Offline check for the tag search + autocomplete word logic — no game needed:
//   mcs -out:$TMPDIR/tq.exe tools/tagquery-check/TagQueryTest.cs Sapphire/Util/TagQuery.cs && mono $TMPDIR/tq.exe
// Prints ALL PASS or each failure.
using System; using System.Collections.Generic; using Sapphire;
static class T {
  static int fails = 0;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }
  static bool M(string q, string tag, string evTag = "") => TagQuery.Match(TagQuery.Parse(q), tag, evTag);
  static void Main() {
    Check(TagQuery.Parse("") == null && TagQuery.Parse("  ,  ") == null && M("", "x"), "blank matches all");
    Check(M("foo", "a foo b") && !M("foo", "bar") && M("FOO", "xfoox"), "substring, case-insensitive");
    Check(M("foo", "", "foo") && !M("foo", "", ""), "eventTag counts");
    Check(M("a, b", "b") && M("a b", "a") && !M("a b", "c"), "side by side is OR");
    Check(M("a AND b", "a b") && !M("a AND b", "a") && M("a && b", "ab"), "AND");
    Check(M("a OR b", "b") && !M("a || b", "c"), "OR");
    Check(M("NOT a", "b") && !M("NOT a", "a") && !M("!a", "a") && M("b AND !a", "b"), "NOT");
    Check(M("a OR b AND c", "a") && !M("a OR b AND c", "b") && M("a OR b AND c", "b c"), "AND binds tighter");
    Check(M("(a OR b) AND c", "b c") && !M("(a OR b) AND c", "a"), "parentheses");
    Check(M("a and b", "and") && !M("a and b", "x"), "lower-case and is a word");
    Check(M("a AND", "a") && M("AND a", "a") && M("(a", "a") && M("a)", "a") && M("a ) b", "b") && M("a AND AND b", "b"), "dangling tolerated");
    Check(M("NOT (a OR b)", "c") && !M("NOT (a OR b)", "b"), "NOT group");

    var w = new List<string>(TagQuery.Words("x  y,z(q)"));
    Check(w.Count == 4 && w[0] == "x" && w[3] == "q", "Words");
    TagQuery.WordAt("foo ba", 6, out int s, out int e); Check(s == 4 && e == 6, "WordAt end");
    TagQuery.WordAt("foo bar", 5, out s, out e); Check(s == 4 && e == 7, "WordAt middle");
    TagQuery.WordAt("a AND ", 6, out s, out e); Check(s == 6 && e == 6, "WordAt after space");
    TagQuery.WordAt("(ab", 3, out s, out e); Check(s == 1 && e == 3, "WordAt after paren");
    var pool = TagQuery.Pool(new[] { "cam1 cam2", "zoomCam", "cam1", "AND" });
    Check(pool.Count == 4 && pool[0] == "AND", "Pool distinct + sorted");
    var sg = TagQuery.Suggest(pool, "cam", 8);
    Check(sg.Count == 3 && sg[0] == "cam1" && sg[1] == "cam2" && sg[2] == "zoomCam", "prefix first, then substring, no operators");
    Check(TagQuery.Suggest(pool, "cam1", 8).Count == 0, "the word itself is not offered");
    Check(TagQuery.Suggest(pool, "", 2).Count == 2, "empty word lists up to max");
    string r = TagQuery.Replace("x AND ca y", 6, 8, "cam1", out int c);
    Check(r == "x AND cam1 y" && c == 10, "Replace");
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
  }
}
