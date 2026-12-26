using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Sapphire
{
    // One fake tile, in tile units from fake tile 0. Rotation/TrackAngle are what the AddObject
    // floor decoration takes; Tail/Sweep/Ccw/Beat drive the planets.
    internal struct FakeTile
    {
        public double X, Y;
        public double Rotation;     // incoming heading
        public double TrackAngle;   // shape only: (rotation + 180 - exit) mod 360
        public bool Midspin, Twirl, Ccw;
        public double Tail;         // back direction, where the orbiting planet starts
        public double Sweep;        // degrees orbited on this tile; 0 on a midspin and the last tile
        public double Beat;         // fake beats from tile 0's hit
        public double Speed;        // the game floor's speed multiplier when captured; 0 = 1
        public int Hold;            // the game's hold arrow/release icon as a CustomFloorIcon (7–10); 0 none
        public double IconAngle;    // that icon's world angle less the floor's own rotation, degrees
    }

    // A planet keyframe on the host tile. Both = snap both planets (duration 0) to a tile;
    // Slide = move both planets' positionOffset to X,Y over Duration (riding a moving tile);
    // otherwise sweep only the orbiting planet's rotationOffset to Rotation over Duration.
    internal struct PlanetKey
    {
        public double Offset;       // host angleOffset, degrees
        public bool Both, Slide;
        public double X, Y;         // positionOffset from tile 0, tile units (NaN: axis unchanged)
        public double Rotation;     // rotationOffset target (absolute, may leave 0..360)
        public double Duration;     // host beats
        public int Tile;            // snap: the fake tile landed on
        public int Move;            // slide: the TileMove whose ease it uses; -1 = linear
    }

    // The position part of a MoveTrack on one fake tile, in host time. X,Y: offset from the tile's
    // own spot in tile units, NaN = that axis left alone. Curve: eased progress for 0..1 of the time.
    internal struct TileMove
    {
        public int Tile;
        public double Offset;       // host angleOffset, degrees
        public double Beats;        // host beats
        public double X, Y;
        public int Ease;            // DOTween Ease, for the writer
        public bool Linear;
        public Func<double, double> Curve;
    }

    // The game's AnimateTrack as one tile takes it: appear type (TrackAnimationType), disappear type
    // (TrackAnimationType2), its lead / trail in beats of Bpm: the tempo at the AnimateTrack's floor
    // (scnGame.ApplyEventsToFloors), or the one before it when the appear half is off. 0 = the track's.
    internal struct TileAnim
    {
        public int In, Out;
        public double Ahead, Behind, Bpm;
    }

    // One move on one fake tile copying the game's own tile appear / disappear (ffxFloorAppearPlus,
    // ffxFloorDisappearPlus). Start: its pose from level start, instant. Null fields stay as they are.
    internal sealed class AnimMove
    {
        public int Tile;
        public bool Start, Appear;
        public double Offset, Beats;            // host angleOffset (degrees), host beats
        public string Ease = "Linear";          // DOTween Ease by name, for the writer
        public double? Opacity, Scale, Spin;    // 0..1 of the track's opacity, % of its size, degrees
        public double[] Pos;                    // offset from its spot, in tiles of the host (Size applied)
    }

    // One track in the decoration stack (MultitrackLayout.Depths).
    internal sealed class StackItem
    {
        public int Id, Layer, Count;   // Count: its fake tiles
        public bool Over;              // over the main track
    }

    /* Pure geometry, timing and planet keyframes for a decoration-built fake track. No Unity or
       game types, so tools/multitrack-check compiles it with mcs and asserts it offline.

       The rules copy the real path (scrLevelMaker.InstantiateFloatFloors, verified in IL):
       Angles[i] is tile i's EXIT heading; 999 makes tile i a midspin, and the tile after it is
       placed back along tile i's entry, i.e. on top of the tile before it, hit in the same instant.
       Spin starts clockwise and flips only on a tile's own twirl: InstantiateFloatFloors flips it
       after a midspin too, but scnGame.ApplyEventsToFloors then resets isCCW (and times every
       floor) from Twirls alone, so a midspin keeps the spin (game floor dump, 2026-11-30). Geometry was
       checked against Once Forgotten, Nothing Remains' hand-built fake floors (26/26 pairs). */
    internal static class MultitrackLayout
    {
        internal const double MidspinAngle = 999;

        internal static double Norm(double a)
        {
            a %= 360;
            return a < 0 ? a + 360 : a;
        }

        internal static FakeTile[] Build(IList<double> angles, ICollection<int> twirls, double size)
        {
            int n = (angles != null ? angles.Count : 0) + 1;
            var t = new FakeTile[n];
            double x = 0, y = 0, prevX = 0, prevY = 0;
            double head = 0, tail = 180;    // tile 0 is entered moving right, like floor 0
            bool ccw = false;
            double beat = 0;
            for (int i = 0; i < n; i++)
            {
                bool tw = twirls != null && twirls.Contains(i);
                if (tw) ccw = !ccw;
                var f = new FakeTile
                {
                    X = x, Y = y, Rotation = Norm(tail + 180), Tail = Norm(tail),
                    Twirl = tw, Ccw = ccw, Beat = beat,
                };
                if (i == n - 1) { f.TrackAngle = 180; t[i] = f; break; }
                if (angles[i] == MidspinAngle)
                {
                    f.Midspin = true;
                    t[i] = f;
                    double nx = prevX, ny = prevY;
                    prevX = x; prevY = y;
                    x = nx; y = ny;
                    tail = head;    // the next tile's back points at this stub
                    continue;
                }
                double exit = Norm(angles[i]);
                f.TrackAngle = Norm(f.Rotation + 180 - exit);
                double sweep = ccw ? Norm(exit - tail) : Norm(tail - exit);
                if (sweep == 0) sweep = 360;
                f.Sweep = sweep;
                t[i] = f;
                beat += sweep / 180.0;
                prevX = x; prevY = y;
                x += size * Math.Cos(exit * Math.PI / 180.0);
                y += size * Math.Sin(exit * Math.PI / 180.0);
                head = exit;
                tail = Norm(exit + 180);
            }
            return t;
        }
        // The track as drawn: the floors captured from the game at the last swap out (tile units,
        // scaled here), else the palette's own layout; then placed in the track's frame (Turn/Mirror).
        internal static FakeTile[] Tiles(MultitrackModel m)
        {
            FakeTile[] t;
            if (m.Captured == null || m.Captured.Count == 0) t = Build(m.Angles, m.Twirls, m.Size);
            else
            {
                t = m.Captured.ToArray();
                for (int i = 0; i < t.Length; i++) { t[i].X *= m.Size; t[i].Y *= m.Size; }
            }
            if (m.Turn == 0 && !m.Mirror) return t;
            for (int i = 0; i < t.Length; i++)
            {
                m.ToWorld(ref t[i].X, ref t[i].Y);
                t[i].Rotation = m.ToWorld(t[i].Rotation);
                t[i].Tail = m.ToWorld(t[i].Tail);
                if (!m.Mirror) continue;
                // A mirror image spins the other way round: same sweeps and beats, spin and shapes reversed.
                t[i].Ccw = !t[i].Ccw;
                t[i].TrackAngle = Norm(-t[i].TrackAngle);
                t[i].IconAngle = -t[i].IconAngle;
            }
            return t;
        }

        internal sealed class PickTrack
        {
            public List<double> Angles = new List<double>();
            public HashSet<int> Twirls = new HashSet<int>();
            public List<double> Bpm = new List<double>();   // per tile: the tempo that lands the next tile on time
            public double LeadSec;                           // tile 0's sweep at the lead tempo
            public FakeTile[] Tiles;                          // Beat in lead-tempo beats; Speed = tile tempo / lead
        }

        /* Main-track hits (picked tiles, in time order) as a track hit at each. Tile 0 leads in, entering
           the first pick the way the main track does (tails: each pick's back direction); pick k is tile
           k+1 and leaves the way its main tile leaves (exits), turning its way (ccw). Each tile runs at
           the tempo that lands the next pick on its time, so scattered picks keep their timing. */
        internal static PickTrack FromPicks(IList<double> secs, IList<double> tails, IList<double> exits, IList<bool> ccw, double leadBpm)
        {
            var p = new PickTrack();
            int n = secs.Count;
            p.Angles.Add(Norm(tails[0] + 180));
            for (int k = 0; k + 1 < n; k++) p.Angles.Add(Norm(exits[k]));
            bool was = false;
            for (int k = 0; k < n; k++) { if (ccw[k] != was) p.Twirls.Add(k + 1); was = ccw[k]; }
            var t = Build(p.Angles, p.Twirls, 1);
            p.LeadSec = t[0].Sweep / 180.0 * 60.0 / leadBpm;
            p.Bpm.Add(leadBpm);
            for (int k = 1; k < n; k++) p.Bpm.Add(t[k].Sweep / 180.0 * 60.0 / Math.Max(1e-6, secs[k] - secs[k - 1]));
            p.Bpm.Add(p.Bpm[p.Bpm.Count - 1]);
            double t0 = secs[0] - p.LeadSec;
            for (int k = 0; k < t.Length; k++)
            {
                t[k].Beat = k == 0 ? 0 : (secs[k - 1] - t0) * leadBpm / 60.0;
                t[k].Speed = p.Bpm[k] / leadBpm;
            }
            p.Tiles = t;
            return p;
        }

        /* Beat drops (BeatDrops): which dropper each hit's fall uses. A dropper is busy from its fall's
           start (hit − fall beats) to its reset (hit + fade beats), beats at that hit's own tempo (spb,
           seconds); the lowest free one takes the next fall in time, a new one when none is. A reset
           at the very moment of a fall counts as busy: the two moves would race. Falls and fades are
           per note, so a dropper stays busy until the latest reset it has taken. */
        internal static int[] DropLanes(IList<double> hits, IList<double> spbs, IList<double> falls, IList<double> fades)
        {
            int n = hits.Count;
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            Array.Sort(order, (a, b) => hits[a].CompareTo(hits[b]));
            var free = new List<double>();   // per dropper: when its reset lands
            var lane = new int[n];
            foreach (int i in order)
            {
                double start = hits[i] - falls[i] * spbs[i];
                int k = free.FindIndex(t => t < start - 1e-6);
                if (k < 0) { k = free.Count; free.Add(double.MinValue); }
                free[k] = Math.Max(free[k], hits[i] + fades[i] * spbs[i]);
                lane[i] = k;
            }
            return lane;
        }

        internal static int[] DropLanes(IList<double> hits, IList<double> spbs, double fall, double fade)
        {
            var falls = new double[hits.Count];
            var fades = new double[hits.Count];
            for (int i = 0; i < falls.Length; i++) { falls[i] = fall; fades[i] = fade; }
            return DropLanes(hits, spbs, falls, fades);
        }

        internal static double HostOffset(double fakeBeat, double startBeat, double hostBpm, double fakeBpm)
            => 180.0 * (startBeat + fakeBeat * hostBpm / fakeBpm);

        internal static double HostBeat(double fakeBeat, MultitrackModel m)
            => HostOffset(fakeBeat, m.StartBeat, m.HostBpm, m.Bpm);

        // An event's angleOffset counts its own floor's beats, which a SetSpeed shortens.
        internal static double EventBeat(FakeTile[] t, int floor, double angleOffset)
        {
            var f = t[Math.Max(0, Math.Min(floor, t.Length - 1))];
            return f.Beat + angleOffset / 180.0 / (f.Speed > 0 ? f.Speed : 1);
        }

        /* One game floor as a fake tile (tile units from floor 0). scrFloor's angles are
           clockwise from up (exitangle = (90 − angle)·deg2rad, floor 0 enters at 270), these
           tiles' are anticlockwise from +x. The sweep is the game's angleLength, so a Hold or
           Pause turns the fake planet as the real one does; the last tile is the caller's. */
        internal static FakeTile FromFloor(double x, double y, double entryDeg, double exitDeg, double sweepDeg,
                                           double sec, double bpm, bool midspin, bool twirl, bool ccw, double tileSize)
        {
            double tail = Norm(90 - entryDeg);
            var f = new FakeTile
            {
                X = x / tileSize, Y = y / tileSize, Tail = tail, Rotation = Norm(tail + 180),
                Midspin = midspin, Twirl = twirl, Ccw = ccw, Beat = sec * bpm / 60.0,
            };
            if (midspin) return f;
            f.TrackAngle = Norm(tail - Norm(90 - exitDeg));
            f.Sweep = sweepDeg;
            return f;
        }

        /* Camera placement (CameraAspect; plain Camera stretches x by the screen aspect). The game reads
           its position in screen units, 20 to the screen height (scrDecoration.UpdateScreenClamp), so
           one unit is ortho/10 world and ortho = 5 at zoom 100; MoveDecorations offsets still count
           tiles (x tileSize), and lockScale keeps the sprites at their tile size at the level's zoom.
           One tile unit is then `pos` position units and `off` offset units. */
        internal static void CameraUnits(double camZoom, double tileSize, out double pos, out double off)
        {
            off = 200.0 / Math.Max(1.0, camZoom);
            pos = off * tileSize;
        }

        // The game folds the count-in into floor 0: (ticks - 1) crotchets of the level's tempo before
        // every later floor (CalculateFloorEntryTimes, editor and play) and, once play starts, that
        // many more half turns of floor 0's sweep (CalculateFloorAngleLengths, Start_Rewind only).
        // Captured beats are in that tempo.
        internal static void StripCountIn(List<FakeTile> tiles, double ticks, bool playing)
        {
            double extra = ticks - 1;
            for (int i = 0; i < tiles.Count; i++)
            {
                var t = tiles[i];
                if (i > 0) t.Beat -= extra;
                else if (playing && !t.Midspin) t.Sweep -= 180 * extra;
                tiles[i] = t;
            }
        }

        /* OFNR's scheme: one planet sits on the tile and the other orbits it; they never swap roles,
           both are the same colour, so the swap a real track does is invisible. A midspin tile
           emits nothing: the tile after it snaps at the same instant, back onto the old pivot,
           with the orbiter already on the stub. The sweep's numeric direction is the spin: a
           tween from 180 to 90 turns clockwise, 180 to 450 counter-clockwise. On the end tile the
           orbiter keeps turning, like a real level's last planets, until spinUntil (host angleOffset:
           when the track hides). */
        internal static List<PlanetKey> Planets(FakeTile[] t, double startBeat, double hostBpm, double fakeBpm, double spinUntil = 0)
        {
            var keys = new List<PlanetKey>();
            double ratio = hostBpm / fakeBpm;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i].Midspin) continue;
                double at = HostOffset(t[i].Beat, startBeat, hostBpm, fakeBpm);
                keys.Add(new PlanetKey { Offset = at, Both = true, X = t[i].X, Y = t[i].Y, Rotation = t[i].Tail, Tile = i });
                if (i == t.Length - 1 && spinUntil > at)
                {
                    double hostBeats = (spinUntil - at) / 180, turn = 180 * (t[i].Speed > 0 ? t[i].Speed : 1) * hostBeats / ratio;
                    keys.Add(new PlanetKey { Offset = at, Rotation = t[i].Tail + (t[i].Ccw ? turn : -turn), Duration = hostBeats });
                    continue;
                }
                if (t[i].Sweep <= 0) continue;
                // The next tile's beat, not sweep/180: a SetSpeed or Pause changes the orbit's time.
                double beats = i + 1 < t.Length ? t[i + 1].Beat - t[i].Beat : t[i].Sweep / 180.0;
                keys.Add(new PlanetKey
                {
                    Offset = at,
                    Rotation = t[i].Tail + (t[i].Ccw ? t[i].Sweep : -t[i].Sweep),
                    Duration = beats * ratio,
                });
            }
            return keys;
        }

        /* A real planet rides the floor it stands on; fake tiles move by baked MoveTracks, so each
           landing snaps to where its tile is at that moment and each tile move during the stay
           becomes a planet move to the same spot. The game's rule, mirrored: a new move of a
           decoration kills the last with complete=true (ffxMoveDecorationsPlus.StartEffect), so a
           tile jumps to the old target when another move starts, and the next landing ends a slide.
           A move already running at the landing, or cut short, is followed in linear steps: its
           ease can't be restarted half-way. */
        internal static List<PlanetKey> Follow(List<PlanetKey> keys, IList<TileMove> moves)
        {
            if (moves == null || moves.Count == 0) return keys;
            var byTile = new Dictionary<int, List<int>>();
            for (int j = 0; j < moves.Count; j++)
            {
                List<int> l;
                if (!byTile.TryGetValue(moves[j].Tile, out l)) byTile[moves[j].Tile] = l = new List<int>();
                l.Add(j);
            }
            // Start order; equal starts keep their list order.
            foreach (var l in byTile.Values)
                l.Sort((a, b) => moves[a].Offset != moves[b].Offset ? moves[a].Offset.CompareTo(moves[b].Offset) : a.CompareTo(b));
            var res = new List<PlanetKey>();
            for (int n = 0; n < keys.Count; n++)
            {
                var k = keys[n];
                List<int> l;
                if (!k.Both || !byTile.TryGetValue(k.Tile, out l)) { res.Add(k); continue; }
                double bx = k.X, by = k.Y, A = k.Offset, L = double.PositiveInfinity;
                for (int q = n + 1; q < keys.Count; q++) if (keys[q].Both) { L = keys[q].Offset; break; }
                // Where each move starts from: the previous one's target (finished or completed by the kill).
                var fx = new double[l.Count + 1]; var fy = new double[l.Count + 1];
                for (int j = 0; j < l.Count; j++)
                {
                    fx[j + 1] = double.IsNaN(moves[l[j]].X) ? fx[j] : moves[l[j]].X;
                    fy[j + 1] = double.IsNaN(moves[l[j]].Y) ? fy[j] : moves[l[j]].Y;
                }
                double vx = 0, vy = 0;
                for (int j = 0; j < l.Count && moves[l[j]].Offset <= A; j++) Eval(moves[l[j]], fx[j], fy[j], A, out vx, out vy);
                k.X = bx + vx; k.Y = by + vy;
                res.Add(k);
                while (n + 1 < keys.Count && !keys[n + 1].Both && keys[n + 1].Offset == A) res.Add(keys[++n]);   // its orbit
                for (int j = 0; j < l.Count; j++)
                {
                    var w = moves[l[j]];
                    double s0 = w.Offset, e = s0 + 180 * Math.Max(0, w.Beats);
                    if (s0 >= L) break;
                    bool cut = j + 1 < l.Count && moves[l[j + 1]].Offset < e;
                    double s1 = cut ? moves[l[j + 1]].Offset : e, a = Math.Max(s0, A), b = Math.Min(s1, L);
                    if (e == s0)
                    {
                        if (s0 > A) res.Add(SlideKey(s0, 0, bx + w.X, by + w.Y, l[j]));   // an instant move
                        continue;
                    }
                    if (b <= a) continue;
                    if (a == s0 && b == e) res.Add(SlideKey(a, (b - a) / 180, bx + w.X, by + w.Y, l[j]));
                    else
                    {
                        int steps = w.Linear || w.Curve == null ? 1 : Math.Max(2, Math.Min(32, (int)Math.Ceiling((b - a) / 180 * 8)));
                        for (int s = 0; s < steps; s++)
                        {
                            double ta = a + (b - a) * s / steps, tb = a + (b - a) * (s + 1) / steps;
                            Eval(w, fx[j], fy[j], tb, out vx, out vy);
                            res.Add(SlideKey(ta, (tb - ta) / 180, bx + vx, by + vy, -1));
                        }
                    }
                    // Cut by the next move inside the stay: the tile jumps to this move's target first.
                    if (cut && s1 > A && s1 < L) res.Add(SlideKey(s1, 0, bx + w.X, by + w.Y, -1));
                }
            }
            return res;
        }

        private static PlanetKey SlideKey(double at, double beats, double x, double y, int move)
            => new PlanetKey { Offset = at, Slide = true, X = x, Y = y, Duration = beats, Move = move };

        // A tile move's offset at host time `at`, from (fx, fy); a NaN axis stays where it was.
        private static void Eval(TileMove w, double fx, double fy, double at, out double x, out double y)
        {
            double f = w.Beats <= 0 ? 1 : Math.Max(0, Math.Min(1, (at - w.Offset) / (180 * w.Beats)));
            double p = w.Linear || w.Curve == null ? f : w.Curve(f);
            x = double.IsNaN(w.X) ? fx : fx + (w.X - fx) * p;
            y = double.IsNaN(w.Y) ? fy : fy + (w.Y - fy) * p;
        }

        // The game's SetSpeed icon for a speed change (scnGame.ApplyEventsToFloors): within 5% none,
        // slower to 45% or less a double snail, faster by 105% or more a double rabbit.
        // 0 none, 1 snail, 2 double snail, 3 rabbit, 4 double rabbit (CustomFloorIcon's values).
        internal static int SpeedIcon(double prev, double cur)
        {
            if (prev <= 0) prev = 1;
            if (cur <= 0) cur = 1;
            double r = (cur - prev) / prev, a = Math.Abs(r);
            if (a <= 0.05) return 0;
            return r <= 0 ? (1 - a > 0.45 ? 1 : 2) : (a >= 1.05 ? 4 : 3);
        }

        // Fake tiles fade in `lead` host beats before the first hit; a negative offset is not allowed.
        internal static double RevealOffset(double startBeat, double lead = 2) => Math.Max(0, 180.0 * (startBeat - lead));

        // The planet leaves tile i when tile i+1 is hit.
        internal static double LeaveOffset(FakeTile[] t, int i, double startBeat, double hostBpm, double fakeBpm)
            => i + 1 < t.Length ? HostOffset(t[i + 1].Beat, startBeat, hostBpm, fakeBpm)
                                : EndOffset(t, startBeat, hostBpm, fakeBpm);

        /* The game's tile animation, per fake tile (ffxFloorAppearPlus / ffxFloorDisappearPlus, IL):
           a tile appears Ahead beats of its AnimateTrack's tempo before its hit (Drop / Rise: twice
           that, falling for Ahead) and disappears Behind of them after the planet reaches the next
           tile, each over min(half its own beat, 0.5 s). minOffset: the song's start, in host degrees.
           Offsets the game gives in world units are 1.5 to a tile; its random ones come from a seeded
           Random here, so a rebuild keeps them. */
        internal static List<AnimMove> AnimMoves(FakeTile[] t, IList<TileAnim> anim, double startBeat, double hostBpm, double fakeBpm, double size, int seed, double minOffset = 0)
        {
            double world = size / 1.5;   // t is already scaled by size
            var list = new List<AnimMove>();
            double hostSpb = 60 / hostBpm, deg = 180 / hostSpb;
            for (int i = 0; i < t.Length; i++)
            {
                var a = anim[i];
                var rnd = new Random(seed * 7919 + i);
                double spb = 60 / (fakeBpm * (t[i].Speed > 0 ? t[i].Speed : 1));
                double beats = Math.Min(0.5 * spb, 0.5) / hostSpb;
                double lead = 60 / (a.Bpm > 0 ? a.Bpm : fakeBpm);
                if (a.In > 0 && a.In <= 8)
                {
                    bool fall = a.In == 7 || a.In == 8;
                    double at = Math.Max(minOffset, HostOffset(t[i].Beat, startBeat, hostBpm, fakeBpm) - (fall ? 2 : 1) * a.Ahead * lead * deg);
                    var s = new AnimMove { Tile = i, Start = true };
                    var e = new AnimMove { Tile = i, Appear = true, Offset = at, Beats = beats, Ease = "OutSine" };
                    switch (a.In)
                    {
                        case 1: case 2:   // Assemble: in from a random spot and tilt
                            double r = (a.In == 1 ? 4 : 8) * world;
                            s.Pos = new[] { Rand(rnd, r), Rand(rnd, r) }; s.Spin = Rand(rnd, 75);
                            e.Pos = new[] { 0.0, 0.0 }; e.Spin = 0;
                            break;
                        case 3:           // Extend: grows out of the tile before
                            s.Scale = 0; s.Pos = i > 0 ? new[] { t[i - 1].X - t[i].X, t[i - 1].Y - t[i].Y } : new[] { 0.0, 0.0 };
                            e.Scale = 100; e.Pos = new[] { 0.0, 0.0 };
                            break;
                        case 4: s.Scale = 0; e.Scale = 100; e.Ease = "OutQuad"; break;
                        case 5: s.Scale = 0; s.Spin = -180; e.Scale = 100; e.Spin = 0; break;
                        case 6: s.Opacity = 0; e.Opacity = 1; e.Ease = "Linear"; break;
                        default:          // Drop / Rise: falls the whole lead, full size an eighth in
                            s.Scale = 0; s.Pos = new[] { 0.0, (a.In == 7 ? 8 : -8) * world };
                            e.Pos = new[] { 0.0, 0.0 }; e.Beats = a.Ahead * lead / hostSpb; e.Ease = "Linear";
                            list.Add(new AnimMove { Tile = i, Appear = true, Offset = at, Beats = e.Beats / 8, Ease = "OutQuad", Scale = 100 });
                            break;
                    }
                    list.Add(s);
                    list.Add(e);
                }
                if (a.Out > 0 && a.Out <= 6 && i + 1 < t.Length)
                {
                    double at = HostOffset(t[i + 1].Beat, startBeat, hostBpm, fakeBpm) + a.Behind * lead * deg;
                    var e = new AnimMove { Tile = i, Offset = at, Beats = beats, Ease = "OutSine" };
                    switch (a.Out)
                    {
                        case 1: case 2:   // Scatter: off to a random spot and tilt
                            double r = (a.Out == 1 ? 4 : 8) * world;
                            e.Pos = new[] { Rand(rnd, r), Rand(rnd, r) }; e.Spin = Rand(rnd, 75);
                            break;
                        case 3: e.Scale = 0; e.Pos = new[] { t[i + 1].X - t[i].X, t[i + 1].Y - t[i].Y }; break;   // Retract into the next tile
                        case 4: e.Scale = 0; e.Ease = "OutQuad"; break;
                        case 5: e.Scale = 0; e.Spin = -180; break;
                        default: e.Opacity = 0; e.Ease = "Linear"; break;
                    }
                    list.Add(e);
                }
            }
            return list;
        }

        /* A hit-split tile's stand-in (MultitrackInsertWriter) moves like the main floor it draws.
           AnimMoves at 60 BPM, where a beat is a second: Offset and Beats come back in seconds
           (Start moves at 0). prev/next: the tiles around it, in tiles from its spot; spot: where
           its hold slide leaves it ({0,0} off a hold), already added to a leaving move's Pos. */
        internal static List<AnimMove> StandInMoves(TileAnim a, double[] prev, double[] next, double[] spot,
                                                    double sec, double nextSec, double spb, int seed)
        {
            var t = new List<FakeTile>();
            if (prev != null) t.Add(new FakeTile { X = prev[0], Y = prev[1], Beat = sec - spb, Speed = 1 / spb });
            int me = t.Count;
            t.Add(new FakeTile { Beat = sec, Speed = 1 / spb });
            if (next != null) t.Add(new FakeTile { X = next[0] - spot[0], Y = next[1] - spot[1], Beat = nextSec, Speed = 1 / spb });
            var anim = new TileAnim[t.Count];
            for (int i = 0; i < anim.Length; i++) anim[i] = a;
            var list = AnimMoves(t.ToArray(), anim, 0, 60, 60, 1, seed).FindAll(x => x.Tile == me);
            foreach (var x in list)
            {
                x.Offset /= 180;
                if (x.Pos != null && !x.Start && !x.Appear) { x.Pos[0] += spot[0]; x.Pos[1] += spot[1]; }
            }
            return list;
        }

        /* Every track's decoration depths, id → [planets, tile 0, tile 1, …]. A decoration's sorting
           order is -depth on layer Bg (depth ≥ 0, under the main track's Floor) or Default (depth < 0,
           over the track and its planets), so a smaller depth is on top either way. Under the main
           track the stack runs from 0 down, over it from -1 up; the higher Layer, then the later
           track, nearest the top. A track's planets go over its tiles, tile 0 (hit first) over the rest. */
        internal static Dictionary<int, int[]> Depths(IList<StackItem> items)
        {
            var r = new Dictionary<int, int[]>();
            var under = new List<StackItem>(); var over = new List<StackItem>();
            foreach (var s in items) (s.Over ? over : under).Add(s);
            Comparison<StackItem> up = (a, b) => a.Layer != b.Layer ? a.Layer.CompareTo(b.Layer) : a.Id.CompareTo(b.Id);
            under.Sort((a, b) => up(b, a));
            over.Sort(up);
            int o = 0;
            foreach (var s in under)
            {
                var d = new int[s.Count + 1];
                for (int i = 0; i <= s.Count; i++) d[i] = o + i;
                r[s.Id] = d; o += s.Count + 1;
            }
            o = 1;
            foreach (var s in over)
            {
                var d = new int[s.Count + 1];
                for (int i = 0; i <= s.Count; i++) d[i] = -(o + s.Count - i);
                r[s.Id] = d; o += s.Count + 1;
            }
            return r;
        }

        /* Custom tile animation presets: an appear pose a tile grows from, and a passed pose it goes
           to, as {scale %, X, Y (its own tiles), spin °}. Index 0 (opacity only) is the model's default. */
        internal static readonly string[] StartPresets = { "Fade", "Grow", "Grow and spin", "Drop", "Rise", "Slide from left", "Slide from right" };
        internal static readonly double[][] StartPoses =
        {
            new double[] { 100, 0, 0, 0 }, new double[] { 0, 0, 0, 0 }, new double[] { 0, 0, 0, -180 },
            new double[] { 100, 0, 3, 0 }, new double[] { 100, 0, -3, 0 }, new double[] { 100, -3, 0, 0 }, new double[] { 100, 3, 0, 0 },
        };
        internal static readonly string[] EndPresets = { "Fade", "Shrink", "Shrink and spin", "Fall", "Float up", "Slide left", "Slide right" };
        internal static readonly double[][] EndPoses =
        {
            new double[] { 100, 0, 0, 0 }, new double[] { 0, 0, 0, 0 }, new double[] { 0, 0, 0, 180 },
            new double[] { 100, 0, -3, 0 }, new double[] { 100, 0, 3, 0 }, new double[] { 100, -3, 0, 0 }, new double[] { 100, 3, 0, 0 },
        };

        // The preset a pose is, or -1 (custom).
        internal static int PresetOf(double[][] poses, double scale, double x, double y, double spin)
        {
            for (int i = 0; i < poses.Length; i++)
            {
                var p = poses[i];
                if (Math.Abs(p[0] - scale) < 1e-6 && Math.Abs(p[1] - x) < 1e-6 && Math.Abs(p[2] - y) < 1e-6 && Math.Abs(p[3] - spin) < 1e-6) return i;
            }
            return -1;
        }

        // The floor an event at a time goes on (the last entered by then) and the seconds after its entry.
        // The floor entered by then (a hair early counts: a hit time and its tile's entry differ in float).
        internal static int FloorAt(IList<double> secs, double time, out double rel)
        {
            int k = 0;
            while (k + 1 < secs.Count && secs[k + 1] <= time + 1e-6) k++;
            rel = Math.Max(0, time - secs[k]);
            return k;
        }

        /* An event written on the host (angleOffset and duration in host beats) moved to the floor
           playing at its time, same seconds: the game starts it at entry + offset/180 · spb and runs
           its duration in its own floor's beats (ffxPlusBase.SetStartTime, SetFxPlusFromComponents).
           Before the first floor's entry it stays on the host. */
        internal static void Rehome(IList<double> secs, IList<double> spb, int host, double offset, double duration,
                                    out int floor, out double newOffset, out double newDuration)
        {
            floor = host; newOffset = offset; newDuration = duration;
            if (host < 0 || host >= secs.Count) return;
            double time = secs[host] + offset / 180.0 * spb[host];
            if (time < secs[0] - 1e-6) return;
            double rel;
            int k = FloorAt(secs, time, out rel);
            if (k == host || !(spb[k] > 0)) return;
            floor = k;
            newOffset = 180.0 * rel / spb[k];
            newDuration = duration * spb[host] / spb[k];
        }

        private static double Rand(Random r, double span) => (r.NextDouble() * 2 - 1) * span;

        internal static double EndOffset(FakeTile[] t, double startBeat, double hostBpm, double fakeBpm)
            => HostOffset(t[t.Length - 1].Beat, startBeat, hostBpm, fakeBpm) + 180.0;

        // Fake beats the hit tag fires on: every landing from tile 1 on. A midspin stub and the tile
        // after it are hit in the same instant, so the stub is skipped and the pair fires once.
        internal static List<double> HitBeats(FakeTile[] t)
        {
            var b = new List<double>();
            for (int i = 1; i < t.Length; i++) if (!t[i].Midspin) b.Add(t[i].Beat);
            return b;
        }

        // Tags are space-separated tokens; "smt1" must not match "smt12".
        internal static bool HasToken(string tags, string token)
        {
            if (string.IsNullOrEmpty(tags) || string.IsNullOrEmpty(token)) return false;
            foreach (var s in tags.Split(' ')) if (s == token) return true;
            return false;
        }
    }

    /* A multitrack as saved in its host's EditorComment. Edits mirror the real editor: a key on
       tile c sets c's exit and the new tile c+1 inherits the old one, so tiles further on keep
       their absolute headings; 999 turns the cursor tile itself into a midspin. */
    internal sealed class MultitrackModel
    {
        internal const string Prefix = "#sapphire-multitrack";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public int Id = 1;
        public double Bpm = 120, StartBeat, Size = 1, OriginX, OriginY = 3;
        /* The track's frame on the level: its own tiles (as built or swapped, tile 0 entered moving
           right, which the track editor can't change) mirrored across x when Mirror, then turned Turn
           degrees anticlockwise. Flipping or rotating the host's tiles changes only this and the origin,
           so Angles, Twirls, Captured and EventsJson keep their timing and still swap as they are. */
        public double Turn;
        public bool Mirror;
        public double HostBpm;   // host tempo the events were written for; a change makes them stale
        public List<double> Angles = new List<double>();
        public HashSet<int> Twirls = new HashSet<int>();
        public string TrackColor = "debb7b", PlanetColor = "ffffff";   // the game's default track colour
        public bool HideOutside = true, FadePassed = true;
        // Tiles appear and go with the main track's AnimateTrack (TileAnim); off = the reveal / passed-tile settings below.
        public bool Mimic = true;
        public bool EndTile;           // Portal icon on the last fake tile, like a real level's end
        public bool Camera;            // placed relative to the camera instead of the host tile
        public int Layer;              // among tracks: the higher on top (MultitrackLayout.Depths)
        public bool OverMain;          // drawn over the main track (and its planets); under it by default
        public bool FromMain;          // made from main-track tiles, still pressed there: Insert hits skips its hits on them
        public string HitTag = "";     // events tagged this are copied onto every fake hit
        // A PlaySound on every fake hit, so the run is heard. The game's HitSound by name: this
        // layer stays game-free for tools/multitrack-check. "" = none.
        public string Hitsound = "";
        public int HitVolume = 100;
        public double Lead = 2, RevealBeats = 1, FadeBeats = 0.5; // host beats: fade-in lead, its length, passed-tile fade
        public int Opacity = 100;      // what the track fades in to
        public bool TileReveal;        // each tile fades in Lead beats before its planet reaches it
        public double OutDelay = 1, OutBeats = 1;   // end fade-out: host beats after the last hit, its length
        public string InEase = "OutSine", OutEase = "OutSine", PassEase = "OutSine"; // DOTween Ease by name
        // Motion with the fade: a tile appears from scale %, offset (its own tiles) and spin (degrees),
        // and a passed tile goes to them.
        public double InScale = 100, InX, InY, InSpin, PassScale = 100, PassX, PassY, PassSpin;
        public string Style = "Standard"; // the game's TrackStyle by name
        // v2: the track as edited in a swap. Captured = the game's floors at the last swap out
        // (tile units, size 1), the only timing source outside a swap; EventsJson = its own
        // events (one GDMiniJSON array, kept verbatim on the comment's second line).
        public List<FakeTile> Captured;
        public string EventsJson = "";
        public bool TimingLocked;      // SetSpeed / Pause inside: the palette can't re-time it
        public string InsertSig = "";  // what the last hit insert was made from; "" = none
        public bool Hits = true;       // its hits are presses on the main track (inserted on sync)
        internal const int MaxFingers = 10;
        public int Fingers = 1;        // keys a hold tapped by this track starts with

        internal string Tag => "smt" + Id;
        internal int TileCount => Angles.Count + 1;
        internal int Clamp(int c) => Math.Max(0, Math.Min(c, Angles.Count));

        internal int Insert(int cursor, double angle)
        {
            cursor = Clamp(cursor);
            Angles.Insert(cursor, angle);
            Shift(cursor + 1, +1);
            return cursor + 1;
        }

        // -1 = refused (tile 0 is the track's start).
        internal int Delete(int cursor)
        {
            cursor = Clamp(cursor);
            if (cursor == 0) return -1;
            Angles.RemoveAt(cursor - 1);
            Twirls.Remove(cursor);
            Shift(cursor + 1, -1);
            return cursor - 1;
        }

        /* A tile key, as the editor treats it: the key pointing back along the cursor tile's entry
           deletes that tile (the red ⊗ button), any other key inserts after it. */
        // deg is a direction on the level (the editor's buttons and keys), Angles are in the track's frame.
        internal int Press(int cursor, double deg)
        {
            cursor = Clamp(cursor);
            deg = ToFrame(deg);
            if (IsBack(MultitrackLayout.Build(Angles, Twirls, Size), cursor, deg))
            {
                int d = Delete(cursor);
                return d < 0 ? cursor : d;
            }
            return Insert(cursor, deg);
        }

        internal double ToWorld(double deg) =>
            deg == MultitrackLayout.MidspinAngle ? deg : MultitrackLayout.Norm((Mirror ? -deg : deg) + Turn);

        internal double ToFrame(double deg) =>
            deg == MultitrackLayout.MidspinAngle ? deg : MultitrackLayout.Norm(Mirror ? Turn - deg : deg - Turn);

        internal void ToWorld(ref double x, ref double y)
        {
            if (Mirror) y = -y;
            double c, s; CosSin(Turn, out c, out s);
            double nx = c * x - s * y;
            y = s * x + c * y; x = nx;
        }

        // The host's tiles were flipped or rotated: mirror across x first when asked (a horizontal
        // flip is that plus a half turn), then turn `turn` degrees anticlockwise about the host tile.
        internal void Reorient(bool mirror, double turn)
        {
            if (mirror) { OriginY = -OriginY; Turn = -Turn; Mirror = !Mirror; }
            double c, s; CosSin(turn, out c, out s);
            double x = OriginX, y = OriginY;
            OriginX = c * x - s * y; OriginY = s * x + c * y;
            Turn = MultitrackLayout.Norm(Turn + turn);
        }

        // Rounded so quarter turns stay exact (cos 90° is 6e-17, not 0).
        private static void CosSin(double deg, out double c, out double s)
        {
            double r = deg * Math.PI / 180;
            c = Math.Round(Math.Cos(r), 12); s = Math.Round(Math.Sin(r), 12);
        }

        // Vanilla UpdateDirectionButton's rule: never on tile 0, a midspin, or a 360 tile.
        internal static bool IsBack(FakeTile[] t, int cursor, double deg)
        {
            if (deg == MultitrackLayout.MidspinAngle || cursor <= 0 || cursor >= t.Length) return false;
            var f = t[cursor];
            if (f.Midspin || f.Sweep >= 360) return false;
            return Math.Abs(MultitrackLayout.Norm(f.Tail - deg + 180) - 180) < 0.01;
        }

        internal void ToggleTwirl(int cursor)
        {
            cursor = Clamp(cursor);
            if (!Twirls.Remove(cursor)) Twirls.Add(cursor);
        }

        private void Shift(int from, int by)
        {
            var moved = new List<int>();
            foreach (int i in Twirls) if (i >= from) moved.Add(i);
            foreach (int i in moved) Twirls.Remove(i);
            foreach (int i in moved) Twirls.Add(i + by);
        }

        internal string Serialize()
        {
            HitTag = CleanTag(HitTag);
            InsertSig = CleanTag(InsertSig);
            var sb = new StringBuilder(Prefix).Append(" v2");
            sb.Append(" id=").Append(Id);
            sb.Append(" bpm=").Append(Bpm.ToString("R", Inv));
            sb.Append(" hb=").Append(HostBpm.ToString("R", Inv));
            sb.Append(" start=").Append(StartBeat.ToString("R", Inv));
            sb.Append(" size=").Append(Size.ToString("R", Inv));
            sb.Append(" ox=").Append(OriginX.ToString("R", Inv));
            sb.Append(" oy=").Append(OriginY.ToString("R", Inv));
            if (Camera) sb.Append(" cam=1");
            if (Turn != 0) sb.Append(" rot=").Append(Turn.ToString("R", Inv));
            if (Mirror) sb.Append(" mir=1");
            var a = new List<string>();
            foreach (var v in Angles) a.Add(v.ToString("R", Inv));
            sb.Append(" a=").Append(string.Join(",", a.ToArray()));
            var tw = new List<int>(Twirls); tw.Sort();
            var ts = new List<string>();
            foreach (var v in tw) ts.Add(v.ToString(Inv));
            sb.Append(" tw=").Append(string.Join(",", ts.ToArray()));
            sb.Append(" tc=").Append(TrackColor).Append(" pc=").Append(PlanetColor);
            sb.Append(" hide=").Append(HideOutside ? 1 : 0).Append(" fade=").Append(FadePassed ? 1 : 0);
            if (!Mimic) sb.Append(" ta=0");
            if (Layer != 0) sb.Append(" ly=").Append(Layer.ToString(Inv));
            if (OverMain) sb.Append(" om=1");
            if (FromMain) sb.Append(" fm=1");
            sb.Append(" end=").Append(EndTile ? 1 : 0);
            if (HitTag.Length > 0) sb.Append(" ht=").Append(HitTag);
            if (Hitsound.Length > 0) sb.Append(" hs=").Append(Hitsound).Append(" hv=").Append(HitVolume.ToString(Inv));
            sb.Append(" lead=").Append(Lead.ToString("R", Inv)).Append(" rv=").Append(RevealBeats.ToString("R", Inv));
            sb.Append(" fb=").Append(FadeBeats.ToString("R", Inv)).Append(" op=").Append(Opacity.ToString(Inv));
            sb.Append(" st=").Append(Style);
            if (TileReveal) sb.Append(" tr=1");
            sb.Append(" od=").Append(OutDelay.ToString("R", Inv)).Append(" ob=").Append(OutBeats.ToString("R", Inv));
            if (InEase != "OutSine") sb.Append(" ie=").Append(InEase);
            if (OutEase != "OutSine") sb.Append(" oe=").Append(OutEase);
            if (PassEase != "OutSine") sb.Append(" pe=").Append(PassEase);
            if (InScale != 100) sb.Append(" isc=").Append(InScale.ToString("R", Inv));
            if (InX != 0) sb.Append(" ix=").Append(InX.ToString("R", Inv));
            if (InY != 0) sb.Append(" iy=").Append(InY.ToString("R", Inv));
            if (InSpin != 0) sb.Append(" isp=").Append(InSpin.ToString("R", Inv));
            if (PassScale != 100) sb.Append(" psc=").Append(PassScale.ToString("R", Inv));
            if (PassX != 0) sb.Append(" px=").Append(PassX.ToString("R", Inv));
            if (PassY != 0) sb.Append(" py=").Append(PassY.ToString("R", Inv));
            if (PassSpin != 0) sb.Append(" psp=").Append(PassSpin.ToString("R", Inv));
            if (TimingLocked) sb.Append(" tl=1");
            if (InsertSig.Length > 0) sb.Append(" is=").Append(InsertSig);
            sb.Append(" hit=").Append(Hits ? 1 : 0);
            if (Fingers != 1) sb.Append(" fg=").Append(Fingers.ToString(Inv));
            if (Captured != null && Captured.Count > 0)
            {
                var c = new List<string>();
                foreach (var f in Captured)
                {
                    int flags = (f.Midspin ? 1 : 0) | (f.Twirl ? 2 : 0) | (f.Ccw ? 4 : 0);
                    string item = string.Join(":", new[] { R(f.X), R(f.Y), R(f.Rotation), R(f.Tail), R(f.TrackAngle),
                        R(f.Sweep), R(f.Beat), flags.ToString(Inv), R(f.Speed > 0 ? f.Speed : 1) });
                    if (f.Hold != 0) item += ":" + f.Hold.ToString(Inv) + ":" + R(f.IconAngle);
                    c.Add(item);
                }
                sb.Append(" cap=").Append(string.Join(";", c.ToArray()));
            }
            if (!string.IsNullOrEmpty(EventsJson)) sb.Append('\n').Append(EventsJson);
            return sb.ToString();
        }

        private static string R(double v) => v.ToString("R", Inv);

        // Null when the text is not a v1/v2 multitrack comment. Clamps what a hand edit could
        // break: BPM 0 divides by zero and a negative start is a negative angleOffset.
        internal static MultitrackModel Parse(string text)
        {
            if (text == null || !(text.StartsWith(Prefix + " v1") || text.StartsWith(Prefix + " v2"))) return null;
            var m = new MultitrackModel();
            int nl = text.IndexOf('\n');
            if (nl >= 0) { m.EventsJson = text.Substring(nl + 1); text = text.Substring(0, nl); }
            bool outSet = false, hitSet = false;
            foreach (var part in text.Split(' '))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq), v = part.Substring(eq + 1);
                switch (k)
                {
                    case "id": int.TryParse(v, NumberStyles.Integer, Inv, out m.Id); break;
                    case "bpm": m.Bpm = Num(v, m.Bpm); break;
                    case "hb": m.HostBpm = Num(v, 0); break;
                    case "start": m.StartBeat = Num(v, 0); break;
                    case "size": m.Size = Num(v, 1); break;
                    case "ox": m.OriginX = Num(v, 0); break;
                    case "oy": m.OriginY = Num(v, 3); break;
                    case "cam": m.Camera = v == "1"; break;
                    case "rot": m.Turn = MultitrackLayout.Norm(Num(v, 0)); break;
                    case "mir": m.Mirror = v == "1"; break;
                    case "a": foreach (var s in v.Split(',')) if (s.Length > 0) m.Angles.Add(Num(s, 0)); break;
                    case "tw": foreach (var s in v.Split(',')) { int i; if (int.TryParse(s, NumberStyles.Integer, Inv, out i)) m.Twirls.Add(i); } break;
                    case "tc": m.TrackColor = v; break;
                    case "pc": m.PlanetColor = v; break;
                    case "hide": m.HideOutside = v == "1"; break;
                    case "fade": m.FadePassed = v == "1"; break;
                    case "ta": m.Mimic = v != "0"; break;
                    case "ly": int.TryParse(v, NumberStyles.Integer, Inv, out m.Layer); break;
                    case "om": m.OverMain = v == "1"; break;
                    case "fm": m.FromMain = v == "1"; break;
                    case "end": m.EndTile = v == "1"; break;
                    case "ht": m.HitTag = v; break;
                    case "hs": m.Hitsound = v; break;
                    case "hv": int.TryParse(v, NumberStyles.Integer, Inv, out m.HitVolume); break;
                    case "lead": m.Lead = Num(v, 2); break;
                    case "rv": m.RevealBeats = Num(v, 1); break;
                    case "fb": m.FadeBeats = Num(v, 0.5); break;
                    case "op": int.TryParse(v, NumberStyles.Integer, Inv, out m.Opacity); break;
                    case "st": if (v.Length > 0) m.Style = v; break;
                    case "tl": m.TimingLocked = v == "1"; break;
                    case "is": m.InsertSig = v; break;
                    case "hit": m.Hits = v == "1"; hitSet = true; break;
                    case "fg": int.TryParse(v, NumberStyles.Integer, Inv, out m.Fingers); break;
                    case "cap": m.Captured = ParseCaptured(v); break;
                    case "tr": m.TileReveal = v == "1"; break;
                    case "od": m.OutDelay = Num(v, 1); break;
                    case "ob": m.OutBeats = Num(v, 1); outSet = true; break;
                    case "ie": m.InEase = v; break;
                    case "oe": m.OutEase = v; break;
                    case "pe": m.PassEase = v; break;
                    case "isc": m.InScale = Num(v, 100); break;
                    case "ix": m.InX = Num(v, 0); break;
                    case "iy": m.InY = Num(v, 0); break;
                    case "isp": m.InSpin = Num(v, 0); break;
                    case "psc": m.PassScale = Num(v, 100); break;
                    case "px": m.PassX = Num(v, 0); break;
                    case "py": m.PassY = Num(v, 0); break;
                    case "psp": m.PassSpin = Num(v, 0); break;
                }
            }
            m.HitTag = CleanTag(m.HitTag);
            m.Bpm = Math.Max(1, m.Bpm);
            m.StartBeat = Math.Max(0, m.StartBeat);
            m.HitVolume = Math.Max(0, Math.Min(m.HitVolume, 100));
            m.Opacity = Math.Max(0, Math.Min(m.Opacity, 100));
            m.Lead = Math.Max(0, m.Lead);
            m.RevealBeats = Math.Max(0, m.RevealBeats);
            m.FadeBeats = Math.Max(0, m.FadeBeats);
            if (!outSet) m.OutBeats = m.RevealBeats;   // before v2's own fade-out, it reused the fade-in length
            if (!hitSet) m.Hits = m.InsertSig.Length > 0;   // before the switch: on where Insert hits was used
            m.Fingers = Math.Max(1, Math.Min(m.Fingers, MaxFingers));
            m.OutDelay = Math.Max(0, m.OutDelay);
            m.OutBeats = Math.Max(0, m.OutBeats);
            m.InScale = Math.Max(0, m.InScale);
            m.PassScale = Math.Max(0, m.PassScale);
            if (m.Size <= 0) m.Size = 1;
            return m;
        }

        private static List<FakeTile> ParseCaptured(string v)
        {
            var list = new List<FakeTile>();
            foreach (var item in v.Split(';'))
            {
                var p = item.Split(':');
                if (p.Length < 8) continue;
                int flags; int.TryParse(p[7], NumberStyles.Integer, Inv, out flags);
                list.Add(new FakeTile
                {
                    X = Num(p[0], 0), Y = Num(p[1], 0), Rotation = Num(p[2], 0), Tail = Num(p[3], 0),
                    TrackAngle = Num(p[4], 0), Sweep = Num(p[5], 0), Beat = Num(p[6], 0),
                    Midspin = (flags & 1) != 0, Twirl = (flags & 2) != 0, Ccw = (flags & 4) != 0,
                    Speed = p.Length > 8 ? Num(p[8], 1) : 1,
                    Hold = p.Length > 10 ? (int)Num(p[9], 0) : 0,
                    IconAngle = p.Length > 10 ? Num(p[10], 0) : 0,
                });
            }
            return list.Count > 0 ? list : null;
        }

        // One token: the saved line splits on spaces, and an eventTag is matched per token.
        internal static string CleanTag(string t)
        {
            if (string.IsNullOrEmpty(t)) return "";
            var sb = new StringBuilder();
            foreach (char c in t) if (!char.IsWhiteSpace(c)) sb.Append(c);
            return sb.ToString();
        }

        // RGB hex, or `old` when it isn't one. The game's own colour fields carry alpha (debb7bff):
        // the tiles' trackColor is RGB only, so that alpha is dropped rather than the value refused.
        internal static string CleanColor(string v, string old)
        {
            v = (v ?? "").Trim().TrimStart('#').ToLowerInvariant();
            if (v.Length == 8) v = v.Substring(0, 6);
            if (v.Length != 6) return old;
            foreach (char c in v) if (!Uri.IsHexDigit(c)) return old;
            return v;
        }

        private static double Num(string s, double fallback)
        {
            double d;
            return double.TryParse(s, NumberStyles.Float, Inv, out d) ? d : fallback;
        }
    }
}
