using System.Collections.Generic;

namespace Sapphire
{
    /* Which track each bar of an open timeline lane goes on: every event type gets its own run of
       tracks, and inside a type a bar takes the first track whose last bar is over. No game types,
       for tools/trackpack-check. */
    internal static class TrackPack
    {
        internal const float Eps = 1e-6f;

        // Bars sorted by type, then start. Fills track; firsts: (first track, type) per type. Returns the track count.
        internal static int Pack(IList<float> from, IList<float> to, IList<int> type, int[] track,
            List<KeyValuePair<int, int>> firsts)
        {
            var ends = new List<float>();     // the current type's tracks: where each one's last bar ends
            var starts = new List<float>();   // and where it starts
            int baseTrack = 0;
            for (int i = 0; i < from.Count; i++)
            {
                if (i == 0 || type[i] != type[i - 1])
                {
                    baseTrack += ends.Count;
                    ends.Clear(); starts.Clear();
                    firsts.Add(new KeyValuePair<int, int>(baseTrack, type[i]));
                }
                // A bar may start where the last one ends; two that start together never share a track.
                int t = 0;
                while (t < ends.Count && !(ends[t] <= from[i] + Eps && starts[t] < from[i] - Eps)) t++;
                if (t == ends.Count) { ends.Add(to[i]); starts.Add(from[i]); }
                else { ends[t] = to[i]; starts[t] = from[i]; }
                track[i] = baseTrack + t;
            }
            return baseTrack + ends.Count;
        }
    }
}
