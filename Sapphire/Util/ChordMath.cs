using System;
using System.Collections.Generic;

namespace Sapphire
{
    /* Grace insert (Flip direction): tile i keeps its beat but sweeps only g, and so do the next
       keys − 2 new tiles; one more new tile sweeps the rest (S − (keys − 1)·g), the "30 150" chord
       charters drop into a straight line. Each short sweep is a hairpin, so an even key count turns
       the path around, and every later facing turns 180° with it (or, when `flip` toggles a Twirl
       on tile i to put the grace on the other side, mirrors), which keeps every later tile's sweep.
       Pure (no Unity), so tools/chord-check runs it offline.

       a = angleData (absolute exit facings, anticlockwise; a floor's entry is the previous facing
       + 180). ccw = tile i's own spin, a Twirl on it included. A Twirl flips its own floor. */
    internal static class ChordMath
    {
        internal const float Midspin = 999f;

        /* False (list untouched) for an odd key count, keys·g ≥ 180, or when tile i has no plain
           sweep wider than its keys − 1 gaps. */
        internal static bool Grace(List<float> a, int i, bool ccw, int keys, double g, bool flip)
        {
            if (a == null || i < 1 || i >= a.Count || !(g > 0) || keys < 2 || keys % 2 != 0 || keys * g >= 180.0) return false;
            if (a[i] == Midspin || a[i - 1] == Midspin) return false;
            int s = ccw ? -1 : 1;                      // exit = entry − s·sweep
            double e = a[i - 1] + 180.0;
            double S = Norm(s * (e - a[i]));
            if (S < 1e-6) S = 360.0;
            if (S <= (keys - 1) * g + 1e-3) return false;
            int s2 = flip ? -s : s;                    // the Twirl toggle flips tile i onward
            double landing = e + 180.0 - s2 * S;       // an even run of hairpins lands where 2 keys do
            double c = a[i] + landing;                 // mirror line when flipped
            for (int k = i + 1; k < a.Count; k++)
                if (a[k] != Midspin) a[k] = (float)Norm(flip ? c - a[k] : a[k] + 180.0);
            var add = new List<float>();
            for (int k = 0; k < keys - 1; k++)
            {
                float f = (float)Norm(e + k * 180.0 - (k + 1) * s2 * g);
                if (k == 0) a[i] = f; else add.Add(f);
            }
            add.Add((float)Norm(landing));
            a.InsertRange(i + 1, add);
            return true;
        }

        /* Stack: tile x becomes the first of `hits − 1` hairpin hits `eps` apart (each turns back by
           180 − eps), an odd run closes on a midspin, and a new tile with x's old facing sweeps what is
           left, so `hits` presses land where x was and nothing after moves or shifts in time.
           Kisaragi's 8-hit stack: 179.9 359.8 … 1259.3, 999, then the old 315 sweeping 225 − 0.7. */
        internal static bool Stack(List<float> a, int x, bool ccw, int hits, double eps)
        {
            if (a == null || x < 1 || x >= a.Count || hits < 2 || !(eps > 0)) return false;
            if (a[x] == Midspin || a[x - 1] == Midspin) return false;
            int s = ccw ? -1 : 1;
            double S = Norm(s * (a[x - 1] + 180.0 - a[x]));
            if (S < 1e-6) S = 360.0;
            int n = hits - 1;
            if (S <= n * eps + 1e-3) return false;
            float old = a[x];
            var add = new List<float>();
            double f = a[x - 1];
            for (int k = 0; k < n; k++)
            {
                f += 180.0 - s * eps;
                if (k == 0) a[x] = (float)Norm(f); else add.Add((float)Norm(f));
            }
            if (n % 2 == 1) add.Add(Midspin);   // an odd run faces back; the midspin turns it round
            add.Add(old);
            a.InsertRange(x + 1, add);
            return true;
        }

        /* Retune every pseudo whose first tap is in `seqs` (sorted floor seqIDs) to tap angle x,
           keeping the rhythm. Indexed by ARRIVAL: F(s) = a[s−1] is floor s's floatDirection, so the
           pseudo tool's clicked tile t gives tap t+1 (F = tap) and its 999 at t+2. (The game's
           floors[s].midSpin is a[s] == 999, one floor earlier: reading it here took the 999 as the
           baseline and re-aimed the tile before the pseudo, bending the track.)
           • midspin pseudos (tap+999 interleaved): tap k → base + sign·(180 − x·k), base = the
             clicked tile's arrival F(s−1), the facing the construction measured from.
           • 2-tile folds [cur ± (180−x), cur+180] and steps [.., cur]: the deviation tile only.
           Returns how many pseudos changed. */
        internal static int Retune(List<float> a, List<int> seqs, double x)
        {
            if (a == null || seqs == null || !(x > 0.0) || x >= 180.0) return 0;
            int floors = a.Count + 1;
            const double eps = 0.5;
            int changed = 0;
            foreach (int s in seqs)
            {
                if (s < 1 || s >= floors || IsMid(a, s) || IsMid(a, s - 1)) continue;   // a 999, or the tile after one
                if (IsMid(a, s + 1))
                {
                    var taps = new List<int> { s };
                    int mid = s + 1;
                    while (mid + 2 < floors && IsMid(a, mid + 2) && !IsMid(a, mid + 1)) { taps.Add(mid + 1); mid += 2; }
                    if (x * taps.Count >= 180.0) continue;   // the last tap would pass the landing
                    double baseF = F(a, s - 1);
                    int sign = Delta(F(a, s) - baseF) >= 0 ? 1 : -1;
                    for (int k = 1; k <= taps.Count; k++)
                        a[taps[k - 1] - 1] = (float)Norm(baseF + sign * (180.0 - x * k));
                    changed++;
                }
                else if (s >= 2 && s + 1 < floors)
                {
                    double cur = F(a, s - 1), t1 = F(a, s), t2 = F(a, s + 1);
                    bool reversed = Math.Abs(Delta(t2 - (cur + 180.0))) < eps;
                    bool returns = Math.Abs(Delta(t2 - cur)) < eps;
                    bool deviates = Math.Abs(Delta(t1 - cur)) > eps && Math.Abs(Delta(t1 - (cur + 180.0))) > eps;
                    if ((!reversed && !returns) || !deviates) continue;
                    a[s - 1] = (float)Norm(cur + (Delta(t1 - cur) >= 0 ? 1 : -1) * (180.0 - x));
                    changed++;
                }
            }
            return changed;
        }

        /* A clockwise tile opens its pseudo (grace, stack, midspin tab, inserted taps) to the left of
           travel, an anticlockwise one to the right. Up/down is on screen; a run going straight up
           or down counts its left as up. True when the tile's own spin puts it on the other side. */
        internal static bool WrongSide(double travel, bool ccw, bool up)
        {
            bool leftIsUp = Math.Cos(travel * Math.PI / 180.0) > -1e-6;
            return !ccw != (up == leftIsUp);
        }

        // Tile i leaves in line with how it came in (straight on or a U-turn): mirroring a pseudo
        // across its run then keeps the tile's own timing.
        internal static bool Straight(List<float> a, int i)
        {
            if (a == null || i < 1 || i >= a.Count || a[i] == Midspin || a[i - 1] == Midspin) return false;
            double d = Math.Abs(Delta(a[i] - a[i - 1]));
            return d < 0.01 || d > 179.99;
        }

        // Tile i's plain sweep in its own spin (0 reads as 360); NaN for the start tile, the last
        // tile, a midspin or the tile right after one.
        internal static double Sweep(List<float> a, int i, bool ccw)
        {
            if (a == null || i < 1 || i >= a.Count || a[i] == Midspin || a[i - 1] == Midspin) return double.NaN;
            double S = Norm((ccw ? -1 : 1) * (a[i - 1] + 180.0 - a[i]));
            return S < 1e-6 ? 360.0 : S;
        }

        /* Pseudo along a path: a tile whose sweep is S turns |r| = |180 − S|, and becomes the pair
           [g, g + |r|] with the pseudo on the inside of the turn, or [g, g − |r|] `outside`. Either
           way the pair still turns |r|. g ≤ 0 = matched: the pair sums to 90 (half a beat), which
           a tile turning 90° or more can't reach. Null when a sweep leaves (0, 360). */
        internal static double[] Pair(double S, double g, bool outside)
        {
            if (!(S >= 0 && S <= 360.0)) return null;
            double r = Math.Abs(180.0 - S) * (outside ? -1 : 1);
            if (g <= 0) g = (90.0 - r) / 2.0;
            double b = g + r;
            if (!(g > 1e-3 && b > 1e-3 && g < 360.0 - 1e-3 && b < 360.0 - 1e-3)) return null;
            return new[] { g, b };
        }

        // Tile i's turn, anticlockwise positive. The level's last tile has no exit, so it carries on
        // the turn of the tile before it. NaN for the start tile, a midspin or the tile after one.
        internal static double Turn(List<float> a, int i)
        {
            if (a == null || i < 1 || i > a.Count || a[i - 1] == Midspin) return double.NaN;
            if (i < a.Count) return a[i] == Midspin ? double.NaN : Delta(a[i] - a[i - 1]);
            return i >= 2 && a[i - 2] != Midspin ? Delta(a[i - 1] - a[i - 2]) : 0.0;
        }

        // The pair for tile i (see Pair), from its turn.
        internal static double[] PairAt(List<float> a, int i, double g, bool outside)
        {
            double t = Turn(a, i);
            return double.IsNaN(t) ? null : Pair(180.0 - t, g, outside);
        }

        /* The Along path dialog's starting angle: the half-beat pseudo of the first tile (lowest
           index) that has one, so its pairs last half a beat. NaN when none has (every tile turns
           90° or more). */
        internal static double HalfBeatAngle(List<float> a, List<int> tiles, bool outside)
        {
            var order = new List<int>(tiles);
            order.Sort();
            foreach (int i in order)
            {
                double[] p = PairAt(a, i, 0.0, outside);
                if (p != null) return p[0];
            }
            return double.NaN;
        }

        /* Whether tile i's pseudo needs a Twirl on tile i (then one on the new tile puts the spin
           back), else Twirls go on the new tile and the tile after it. The pseudo opens to the left
           of travel (+1) or the right; the inside is the way the tile turns, and a straight tile's
           inside is its spin's own side. */
        internal static bool TwirlsTile(List<float> a, int i, bool ccw, bool outside)
        {
            int s = ccw ? -1 : 1;
            double t = Turn(a, i);
            int side = t > 1e-6 ? 1 : t < -1e-6 ? -1 : s;
            return (outside ? -side : side) != s;
        }

        /* Tile i takes the pseudo facing and a new tile i+1 takes its old facing, so every later tile
           stays where it was; on the level's last tile the new tile just goes after it. The caller
           toggles the Twirls TwirlsTile names. Null (list untouched) when tile i has no turn or the
           pair doesn't fit. */
        internal static double[] AlongPath(List<float> a, int i, bool ccw, double g, bool outside)
        {
            double[] p = PairAt(a, i, g, outside);
            if (p == null) return null;
            int s = (ccw ? -1 : 1) * (TwirlsTile(a, i, ccw, outside) ? -1 : 1);   // tile i's spin with its Twirl
            float d = (float)Norm(a[i - 1] + 180.0 - s * p[0]);
            if (i == a.Count) { a.Add(d); return p; }
            float old = a[i];
            a[i] = d;
            a.Insert(i + 1, old);
            return p;
        }

        private static double F(List<float> a, int s) { return s >= 1 && s - 1 < a.Count ? a[s - 1] : 0.0; }
        private static bool IsMid(List<float> a, int s) { return s >= 1 && s - 1 < a.Count && a[s - 1] == Midspin; }
        private static double Delta(double d) => ((d % 360.0) + 540.0) % 360.0 - 180.0;

        private static double Norm(double x)
        {
            x %= 360.0;
            if (x < 0) x += 360.0;
            return Math.Abs(x - 360.0) < 1e-4 ? 0.0 : x;
        }
    }
}
