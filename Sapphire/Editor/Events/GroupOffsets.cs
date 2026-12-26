using System;

namespace Sapphire
{
    /* PositionTrack offsets that keep a turned run of tiles in one piece. The game turns a tile
       about its own centre but still places the next one along the unturned path; with Stick to
       Floors the planets leave along the turned one. So each step here is turned by the tile it
       leaves, which puts the next tile where the planets land. */
    internal static class GroupOffsets
    {
        /* Index 0 is the run's first tile, which stays where it is. sx/sy[i]: the game's own step
           from tile i-1 to i, in tiles. turn[i]: tile i's drawn rotation, degrees anticlockwise.
           just[i]: its offset doesn't carry to later tiles. ox/oy[0] holds the first tile's own
           offset; the rest are filled in. The step into each new group is `gap` times as long. */
        internal static void Solve(double[] sx, double[] sy, double[] turn, bool[] just, int group, double gap,
                                   double[] ox, double[] oy)
        {
            double x = ox[0], y = oy[0];                      // drawn minus unturned position
            double cx = just[0] ? 0 : x, cy = just[0] ? 0 : y;   // the part later tiles inherit
            for (int i = 1; i < sx.Length; i++)
            {
                double a = turn[i - 1] * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
                double k = i % group == 0 ? gap : 1.0;
                x += k * (c * sx[i] - s * sy[i]) - sx[i];
                y += k * (s * sx[i] + c * sy[i]) - sy[i];
                ox[i] = x - cx; oy[i] = y - cy;
                if (!just[i]) { cx = x; cy = y; }
            }
        }
    }
}
