using System;
using System.Collections.Generic;
using System.Text;

namespace Sapphire
{
    /* Tag search for the bulk editor and the word logic behind tag autocomplete. Pure (no Unity),
       so tools/tagquery-check runs it offline.

       Query: a word matches by substring, case-insensitive. AND / OR / NOT (also && || !) and
       parentheses combine words; words side by side mean OR, so the old "a, b" list still works.
       Operators are upper case only, so a lower-case "and" stays a tag. A dangling operator or an
       unbalanced parenthesis is ignored rather than rejected: the panel filters as you type. */
    internal static class TagQuery
    {
        // null = blank query, which matches everything. The predicate takes lower-case text.
        internal static Func<string, bool> Parse(string q)
        {
            var t = Tokens(q);
            int i = 0;
            Func<string, bool> f = null;
            while (i < t.Count)
            {
                f = Join(f, Or(t, ref i), false);
                if (i < t.Count && t[i] == ")") i++;   // stray close
            }
            return f;
        }

        internal static bool Match(Func<string, bool> q, string a, string b)
            => q == null || q(((a ?? "") + "\n" + (b ?? "")).ToLowerInvariant());

        private static List<string> Tokens(string q)
        {
            var l = new List<string>();
            var sb = new StringBuilder();
            foreach (char ch in q ?? "")
            {
                if (ch == '(' || ch == ')') { Flush(l, sb); l.Add(ch.ToString()); }
                else if (char.IsWhiteSpace(ch) || ch == ',') Flush(l, sb);
                else if (ch == '!' && sb.Length == 0) l.Add("!");
                else sb.Append(ch);
            }
            Flush(l, sb);
            return l;
        }

        private static void Flush(List<string> l, StringBuilder sb)
        {
            if (sb.Length > 0) { l.Add(sb.ToString()); sb.Length = 0; }
        }

        private static bool IsOr(string t) => t == "OR" || t == "||";
        private static bool IsAnd(string t) => t == "AND" || t == "&&";
        private static bool IsNot(string t) => t == "NOT" || t == "!";

        private static Func<string, bool> Or(List<string> t, ref int i)
        {
            var left = And(t, ref i);
            while (i < t.Count && t[i] != ")")
            {
                if (IsOr(t[i])) i++;   // else: side by side, an implicit OR
                left = Join(left, And(t, ref i), false);
            }
            return left;
        }

        private static Func<string, bool> And(List<string> t, ref int i)
        {
            var left = Not(t, ref i);
            while (i < t.Count && IsAnd(t[i])) { i++; left = Join(left, Not(t, ref i), true); }
            return left;
        }

        private static Func<string, bool> Not(List<string> t, ref int i)
        {
            if (i < t.Count && IsNot(t[i]))
            {
                i++;
                var x = Not(t, ref i);
                if (x == null) return null;
                return s => !x(s);
            }
            return Atom(t, ref i);
        }

        // Consumes at least one token unless at ")" or the end, so the loops above always advance.
        private static Func<string, bool> Atom(List<string> t, ref int i)
        {
            if (i >= t.Count || t[i] == ")") return null;
            string w = t[i++];
            if (w == "(")
            {
                var x = Or(t, ref i);
                if (i < t.Count && t[i] == ")") i++;
                return x;
            }
            if (IsAnd(w) || IsOr(w)) return null;   // dangling operator
            string lw = w.ToLowerInvariant();
            return s => s.IndexOf(lw, StringComparison.Ordinal) >= 0;
        }

        private static Func<string, bool> Join(Func<string, bool> a, Func<string, bool> b, bool and)
        {
            if (a == null) return b;
            if (b == null) return a;
            if (and) return s => a(s) && b(s);
            return s => a(s) || b(s);
        }

        // ── autocomplete words ──────────────────────────────────────────────

        private static bool IsSep(char c) => char.IsWhiteSpace(c) || c == ',' || c == '(' || c == ')' || c == '!';

        // The words of a tag field ("a b" holds two tags).
        internal static IEnumerable<string> Words(string s)
        {
            if (string.IsNullOrEmpty(s)) yield break;
            int st = -1;
            for (int k = 0; k <= s.Length; k++)
            {
                bool sep = k == s.Length || IsSep(s[k]);
                if (!sep) { if (st < 0) st = k; }
                else if (st >= 0) { yield return s.Substring(st, k - st); st = -1; }
            }
        }

        // Bounds [start, end) of the word the caret is in or just after.
        internal static void WordAt(string text, int caret, out int start, out int end)
        {
            text = text ?? "";
            caret = Math.Max(0, Math.Min(caret, text.Length));
            start = caret;
            while (start > 0 && !IsSep(text[start - 1])) start--;
            end = caret;
            while (end < text.Length && !IsSep(text[end])) end++;
        }

        // Prefix matches first, then substring matches; never the word itself or an operator.
        internal static List<string> Suggest(List<string> pool, string word, int max)
        {
            var pre = new List<string>();
            var mid = new List<string>();
            word = word ?? "";
            foreach (var p in pool)
            {
                if (pre.Count >= max) break;
                if (string.Equals(p, word, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsAnd(p) || IsOr(p) || IsNot(p)) continue;
                if (p.StartsWith(word, StringComparison.OrdinalIgnoreCase)) pre.Add(p);
                else if (word.Length > 0 && p.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) mid.Add(p);
            }
            for (int k = 0; k < mid.Count && pre.Count < max; k++) pre.Add(mid[k]);
            return pre;
        }

        internal static string Replace(string text, int start, int end, string pick, out int caret)
        {
            text = text ?? "";
            string r = text.Substring(0, start) + pick + text.Substring(end);
            caret = start + pick.Length;
            return r;
        }

        // Distinct words of every value, sorted, for Suggest.
        internal static List<string> Pool(IEnumerable<string> values)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (values != null) foreach (var v in values) foreach (var w in Words(v)) set.Add(w);
            var l = new List<string>(set);
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }
    }
}
