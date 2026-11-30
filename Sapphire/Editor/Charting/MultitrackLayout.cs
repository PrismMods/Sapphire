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
    }

    // A planet keyframe on the host tile. Both = snap both planets (duration 0) to a tile;
    // otherwise sweep only the orbiting planet's rotationOffset to Rotation over Duration.
    internal struct PlanetKey
    {
        public double Offset;       // host angleOffset, degrees
        public bool Both;
        public double X, Y;         // snap: positionOffset from tile 0, tile units
        public double Rotation;     // rotationOffset target (absolute, may leave 0..360)
        public double Duration;     // host beats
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
        // scaled here), else the palette's own layout.
        internal static FakeTile[] Tiles(MultitrackModel m)
        {
            if (m.Captured == null || m.Captured.Count == 0) return Build(m.Angles, m.Twirls, m.Size);
            var t = m.Captured.ToArray();
            for (int i = 0; i < t.Length; i++) { t[i].X *= m.Size; t[i].Y *= m.Size; }
            return t;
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
           tween from 180 to 90 turns clockwise, 180 to 450 counter-clockwise. */
        internal static List<PlanetKey> Planets(FakeTile[] t, double startBeat, double hostBpm, double fakeBpm)
        {
            var keys = new List<PlanetKey>();
            double ratio = hostBpm / fakeBpm;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i].Midspin) continue;
                double at = HostOffset(t[i].Beat, startBeat, hostBpm, fakeBpm);
                keys.Add(new PlanetKey { Offset = at, Both = true, X = t[i].X, Y = t[i].Y, Rotation = t[i].Tail });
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

        // Fake tiles fade in `lead` host beats before the first hit; a negative offset is not allowed.
        internal static double RevealOffset(double startBeat, double lead = 2) => Math.Max(0, 180.0 * (startBeat - lead));

        // The planet leaves tile i when tile i+1 is hit.
        internal static double LeaveOffset(FakeTile[] t, int i, double startBeat, double hostBpm, double fakeBpm)
            => i + 1 < t.Length ? HostOffset(t[i + 1].Beat, startBeat, hostBpm, fakeBpm)
                                : EndOffset(t, startBeat, hostBpm, fakeBpm);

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
        public double HostBpm;   // host tempo the events were written for; a change makes them stale
        public List<double> Angles = new List<double>();
        public HashSet<int> Twirls = new HashSet<int>();
        public string TrackColor = "ffffff", PlanetColor = "ffffff";
        public bool HideOutside = true, FadePassed = true;
        public bool EndTile;           // Portal icon on the last fake tile, like a real level's end
        public bool Camera;            // placed relative to the camera instead of the host tile
        public string HitTag = "";     // events tagged this are copied onto every fake hit
        // A PlaySound on every fake hit, so the run is heard. The game's HitSound by name: this
        // layer stays game-free for tools/multitrack-check. "" = none.
        public string Hitsound = "";
        public int HitVolume = 100;
        public double Lead = 2, RevealBeats = 1, FadeBeats = 0.5; // host beats: fade-in lead, its length, passed-tile fade
        public int Opacity = 100;      // what the track fades in to
        public string Style = "Standard"; // the game's TrackStyle by name
        // v2: the track as edited in a swap. Captured = the game's floors at the last swap out
        // (tile units, size 1), the only timing source outside a swap; EventsJson = its own
        // events (one GDMiniJSON array, kept verbatim on the comment's second line).
        public List<FakeTile> Captured;
        public string EventsJson = "";
        public bool TimingLocked;      // SetSpeed / Pause inside: the palette can't re-time it
        public string InsertSig = "";  // what the last hit insert was made from; "" = none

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
        internal int Press(int cursor, double deg)
        {
            cursor = Clamp(cursor);
            if (IsBack(MultitrackLayout.Build(Angles, Twirls, Size), cursor, deg))
            {
                int d = Delete(cursor);
                return d < 0 ? cursor : d;
            }
            return Insert(cursor, deg);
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
            var a = new List<string>();
            foreach (var v in Angles) a.Add(v.ToString("R", Inv));
            sb.Append(" a=").Append(string.Join(",", a.ToArray()));
            var tw = new List<int>(Twirls); tw.Sort();
            var ts = new List<string>();
            foreach (var v in tw) ts.Add(v.ToString(Inv));
            sb.Append(" tw=").Append(string.Join(",", ts.ToArray()));
            sb.Append(" tc=").Append(TrackColor).Append(" pc=").Append(PlanetColor);
            sb.Append(" hide=").Append(HideOutside ? 1 : 0).Append(" fade=").Append(FadePassed ? 1 : 0);
            sb.Append(" end=").Append(EndTile ? 1 : 0);
            if (HitTag.Length > 0) sb.Append(" ht=").Append(HitTag);
            if (Hitsound.Length > 0) sb.Append(" hs=").Append(Hitsound).Append(" hv=").Append(HitVolume.ToString(Inv));
            sb.Append(" lead=").Append(Lead.ToString("R", Inv)).Append(" rv=").Append(RevealBeats.ToString("R", Inv));
            sb.Append(" fb=").Append(FadeBeats.ToString("R", Inv)).Append(" op=").Append(Opacity.ToString(Inv));
            sb.Append(" st=").Append(Style);
            if (TimingLocked) sb.Append(" tl=1");
            if (InsertSig.Length > 0) sb.Append(" is=").Append(InsertSig);
            if (Captured != null && Captured.Count > 0)
            {
                var c = new List<string>();
                foreach (var f in Captured)
                {
                    int flags = (f.Midspin ? 1 : 0) | (f.Twirl ? 2 : 0) | (f.Ccw ? 4 : 0);
                    c.Add(string.Join(":", new[] { R(f.X), R(f.Y), R(f.Rotation), R(f.Tail), R(f.TrackAngle),
                        R(f.Sweep), R(f.Beat), flags.ToString(Inv), R(f.Speed > 0 ? f.Speed : 1) }));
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
                    case "a": foreach (var s in v.Split(',')) if (s.Length > 0) m.Angles.Add(Num(s, 0)); break;
                    case "tw": foreach (var s in v.Split(',')) { int i; if (int.TryParse(s, NumberStyles.Integer, Inv, out i)) m.Twirls.Add(i); } break;
                    case "tc": m.TrackColor = v; break;
                    case "pc": m.PlanetColor = v; break;
                    case "hide": m.HideOutside = v == "1"; break;
                    case "fade": m.FadePassed = v == "1"; break;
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
                    case "cap": m.Captured = ParseCaptured(v); break;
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

        private static double Num(string s, double fallback)
        {
            double d;
            return double.TryParse(s, NumberStyles.Float, Inv, out d) ? d : fallback;
        }
    }
}
