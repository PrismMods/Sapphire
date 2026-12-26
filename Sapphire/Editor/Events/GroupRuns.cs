using System;
using System.Collections.Generic;

namespace Sapphire
{
    /* Where a group's folder markers go on one tile, so that the order of its events never changes: a
       folder holds a run of neighbours, so members with other events between them take several runs.
       A run never cuts a folder in two: it takes in a whole nested folder when all of it is chosen,
       else it stays inside it. No game types, for tools/groupruns-check. */
    internal static class GroupRuns
    {
        internal const int Event = 0, Start = 1, End = 2;   // EventFolders' kinds

        // First and last index of each run, in order. kinds: the tile's events in level order.
        internal static List<KeyValuePair<int, int>> Find(IList<int> kinds, Func<int, bool> chosen)
        {
            var match = new int[kinds.Count];   // a start's end; -1: none, it runs to the tile's end
            var open = new Stack<int>();
            for (int i = 0; i < match.Length; i++)
            {
                match[i] = -1;
                if (kinds[i] == Start) open.Push(i);
                else if (kinds[i] == End && open.Count > 0) match[open.Pop()] = i;
            }
            var runs = new List<KeyValuePair<int, int>>();
            Walk(kinds, chosen, match, 0, match.Length - 1, runs);
            return runs;
        }

        private static void Walk(IList<int> kinds, Func<int, bool> chosen, int[] match, int from, int to, List<KeyValuePair<int, int>> runs)
        {
            int a = -1, b = -1;
            Action flush = () => { if (a >= 0) runs.Add(new KeyValuePair<int, int>(a, b)); a = -1; };
            for (int i = from; i <= to; i++)
            {
                int last = i;
                bool take = false, pass = false;
                if (kinds[i] == Event) take = chosen(i);
                else if (kinds[i] == Start && match[i] >= 0)
                {
                    last = match[i];
                    int events = 0, picked = 0;
                    for (int k = i + 1; k < last; k++)
                        if (kinds[k] == Event) { events++; if (chosen(k)) picked++; }
                    take = events > 0 && picked == events;
                    pass = events == 0;   // an empty folder between two members breaks nothing
                    if (!take && !pass) { flush(); Walk(kinds, chosen, match, i + 1, last - 1, runs); }
                }
                if (take) { if (a < 0) a = i; b = last; }
                else if (!pass) flush();
                i = last;
            }
            flush();
        }
    }
}
