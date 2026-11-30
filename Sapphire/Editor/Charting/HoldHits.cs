using System;
using System.Collections.Generic;

namespace Sapphire
{
    /* Hold + extra hits on one real path: the hold is cut at every extra hit into a chain of Hold
       tiles. In scrPlayer.UpdateHoldKeys a press on a hold whose next tile is also a hold hits that
       next tile, and the new hold then tracks only the keys pressed that frame
       (IterateValidKeysHeld with onlyPressedKeys) — so each extra hit is a fresh press that carries
       the hold on, and letting go of the earlier key is safe. Game-free: tools/holdhits-check
       compiles it alone. */
    internal static class HoldHits
    {
        internal struct Seg
        {
            public double Angle;   // charter (relative) travel of the tile, degrees
            public int Turns;      // Hold.duration: whole extra turns, two beats each
        }

        internal const int MaxHits = 64;
        // 0 and 360 both face straight back, which scnEditor.CreateFloor reads as backspace.
        internal const double MinAngle = 0.01;

        // Extra hits at first, first + every, … strictly inside (0, hold).
        internal static List<double> Hits(double hold, double first, double every)
        {
            var hits = new List<double>();
            if (!(hold > 0) || !(first > 0) || !(every > 0)) return hits;
            for (int k = 0; k < MaxHits; k++)
            {
                double b = first + k * every;
                if (b >= hold - 1e-6) break;
                hits.Add(b);
            }
            return hits;
        }

        // One hold tile per gap between 0, the hits and the hold's end.
        internal static List<Seg> Plan(double hold, IList<double> hits)
        {
            var segs = new List<Seg>();
            if (!(hold > 0)) return segs;
            double at = 0;
            foreach (double h in hits) { segs.Add(Split(h - at)); at = h; }
            segs.Add(Split(hold - at));
            return segs;
        }

        // Whole turns go to the Hold; an even beat count lands on a hairpin a hundredth of a
        // degree short (about 0.00006 beat).
        internal static Seg Split(double beats)
        {
            int turns = (int)Math.Floor(beats / 2.0 + 1e-9);
            double angle = (beats - 2.0 * turns) * 180.0;
            if (angle < MinAngle && turns > 0) { turns--; angle += 360.0; }
            angle = Math.Max(MinAngle, Math.Min(360.0 - MinAngle, angle));
            return new Seg { Angle = angle, Turns = turns };
        }

        internal static double Beats(Seg s) => s.Angle / 180.0 + 2.0 * s.Turns;

        /* The hits as a multitrack lane hosted on the first hit's tile: absolute exit facings in
           MultitrackLayout.Build's walk (entered moving right, clockwise). A lane tile spans at
           most one turn, so a gap over two beats has no lane form: null. */
        internal static List<double> LaneAngles(IList<double> hits)
        {
            var exits = new List<double>();
            double tail = 180;
            for (int i = 1; i < hits.Count; i++)
            {
                double gap = hits[i] - hits[i - 1];
                if (gap > 2.0 + 1e-9) return null;
                double exit = MultitrackLayout.Norm(tail - gap * 180.0);
                exits.Add(exit);
                tail = MultitrackLayout.Norm(exit + 180);
            }
            return exits;
        }
    }
}
