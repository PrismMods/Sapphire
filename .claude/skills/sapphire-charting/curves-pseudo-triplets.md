# Curved paths, pseudo curves and triplet chord runs

Source: 이하늘, "요즘 자주 보이는 고렙 채보 올인원 강좌 | ADOFAI Custom", YouTube `NcRde5kmTQ4`
(2026-05-09, 5:26). The user's pick for the best guide to how high-level charters build these
patterns. The video has no narration. The rules come from its description and on-screen captions.
The angles were read off the editor in the frames and checked against the tile readouts shown there.
Chapters: 33.75° pseudo 0:00, curved path 0:18, curve + pseudo 1:34 (forward run 2:59), triplet
3-chords 4:01, showcase 5:16.

**Notation.** A tile's *sweep* is the angle the planet turns on it, so its beat length is
sweep/180. It is also the number the editor prints on a selected tile, and a multi-selection
prints the sum of its tiles' sweeps (the video uses that to check groups). A sweep `s` turns the
path by `180 − s`, in the direction of the current spin. Angle-pad token *i* is the sweep of floor
`anchor + i`, and its `t` puts a Twirl on that floor, so the anchor takes the first token (see
`PseudoBuild.Build`). The pad's swirl toggle drops that first twirl.

## 1. Curved path (곡선 길)

- n tiles per half turn: every sweep = `180 − 180/n`. n = 8 gives 157.5, 12 gives 165, 16 gives
  168.75 and 32 gives 174.375. 180 gives 179, which is nearly straight. In the pad: `(180-180/8)*8`.
- S-bend: a Twirl on the junction tile, and the same sweep then bends the other way.
- Rhythm: to keep one hit per beat, put a SetSpeed multiplier of `new sweep / previous sweep` on the
  first tile of each new curvature. Straight to 157.5 is ×0.875 (157.5/180), and 157.5 to 165 is
  ×165/157.5. This is the magic-shape formula. Sapphire's Magic Shape *Multiply with BPM* writes it
  per tile. The video types the ratio as an expression in the multiplier field.
- By hand: you compute the angle once, then write one SetSpeed per curvature change by hand.

## 2. Pseudo along a curve (곡선 길 + 동타)

Construction (0:00 and 1:34): build a curve whose sweep is `180 − r`, then walk its tiles in order.
Select one, create the pseudo partner after it with the angle field (sweep `a`), put a Twirl on
the partner, then put a Twirl on the next curve tile. Every curve tile keeps its absolute facing,
so the run still follows the curve. Each original tile becomes a pair:

```
[ curve tile: sweep a ] [ partner: sweep a + r ]     (r = 180 − curve sweep, signed)
```

Every tile carries a Twirl except the first curve tile. Each pair still bends `r`, like the curve
tile it replaced. The checks below are the readouts in the video, and they match this model. A
freshly made 33.75 partner reads 303.75, because it is still on the old spin. After its Twirl it
reads 56.25, and the next curve tile reads 202.5 until that tile gets its own Twirl.

- **Timing changes.** A pair lasts `(2a + r)/180` beats, not `(180 − r)/180`. To keep one pair per
  old beat, put a SetSpeed multiplier of `(2a + r) / previous sweep` on the pair. The video puts it
  as "the two tiles' sum over the previous tile".
- **Matched angle.** `a = (90 − r)/2` makes every pair exactly 90, which is ½ beat, with no
  SetSpeed. It gives 8th-note pseudos:

  | Tiles per half turn | Curve sweep | Matched `a` | Pair (sweeps) |
  |---|---|---|---|
  | 4 | 135 | 22.5 | 22.5 + 67.5 |
  | 6 | 150 | 30 | 30 + 60 |
  | 8 | 157.5 | 33.75 | 33.75 + 56.25 |

  This is the video's opening point. A 22.5° pseudo turns half a turn in 4 hits, 30° in 6 and
  33.75° in 8.
- **Fresh run in the pad:** `(33.75t 56.25t)*8` with the swirl toggle on is the video's half
  circle. Without the toggle you get the same run mirrored.
- **Pseudo angle.** The video recommends 30°. Small pseudos (15°) fold each pair back over the
  last one. The video spreads them with ScaleRadius ("행성 반경 범위", 200%) along the run.
- **ScaleRadius spaces floors** (IL 3.4.0, `ApplyEventsToFloors`): a floor's `radiusScale` (set by a
  ScaleRadius ON that floor, then persisting) lengthens the segment INTO it by `(scale − 1) ×
  tileSize`; tileSize is the planet radius, the normal floor spacing. A uniform 200% only scales
  the folded run up (pairs still 0.78 tile apart at 16 pairs, 22.5°). Alternate it: 200% on each
  pair's first tile (the forward jump into it), the old radius back on its partner, and every pair
  stays one tile across with ≥ 1.1 tiles to the next. The curved-path tool's **Pseudo circle**
  shape writes that: pairs `[a, S − a]`, `S = 360 − 360/N`, SetSpeed ×S/180 for one pair per beat.
  The planet orbits at its NEXT floor's radiusScale (`scrPlanet.Update` reads
  `currfloor.nextfloor.radiusScale`), so a wide jump is smooth, but the radius after a wide floor
  stays wide until the next floor carries its own event: a wide gap into the tile after a run needs
  a restore on the tile after THAT (the tool sets it on the next appended tile through an
  `InsertFloatFloor`/`InsertCharFloor` postfix; `angleData.Insert(seq)` creates floor seq + 1).
  A PositionTrack gap would leave the orbit short, so the planet would snap across it (read from IL, not tried).
  The way a pseudo run curves follows the planet's spin (clockwise: left), and a mirrored sweep
  changes the rhythm, so the other way is a Twirl on the anchor plus one on the last tile.
- **Forward run (전진, 2:59).** On a near-straight curve (179, so r = ±1) with 15° pseudos, the
  pairs are 15 and 15 ± 1 and march almost straight. The video spaces them with ScaleRadius 200%.
  Unscaled, such a run is very fast: one 15° tile at 100 BPM plays at 1200 BPM. The SetSpeed above
  puts it back on the beat.
- **By hand:** each curve tile takes 3 to 4 actions (select, type, create, twirl, twirl). It is
  easy to break the twirl parity, so that the rest mirrors, and every SetSpeed is computed by hand.
- **In Sapphire:** the pseudo tool's *Along path* mode does the whole run in one undo step
  (`ChordInsert.Along`, math `ChordMath.AlongPath`, checked by `tools/chord-check`). ▲ = inside of
  the turn `[a, a + |r|]`, ▼ = outside `[a, a − |r|]` (matched `a = (90 + |r|)/2`). The video's
  construction (Twirls on partner and next tile) is the inside only when the tile sweeps under 180;
  a tile sweeping over 180 (turning against the spin, e.g. an untwirled 270° corner) needs the
  Twirl on the tile and the partner instead. The 2+ tile dialog pre-fills the Angle box with the
  first tile's matched angle (`ChordMath.HalfBeatAngle`); a tile turning 90°+ has none.

## 3. Triplet 3-chords (셋잇단 3동타, 4:01)

The video's whole rule is that the three tiles of a group sum to 240. A group then lasts 4/3 beat,
so three groups fill four beats (half-note triplets), with no SetSpeed. The group's sweeps are
`[a, b, c]` with `a + b + c = 240`.

- **No twirls**, `(30 30 180)*6`: each group turns 60°, and six groups close a hexagonal ring
  (the video's "일반적인 모양").
- **Straight staircase (일자):** put a Twirl on the 2nd tile of each group and on the 1st tile of
  the next group. A selected group reads 240 with swirls on its 2nd tile and the following group's
  1st. With a = 30 the steps run straight. In the pad: `30 30t 180 (30t 30t 180)*5`.
- **Bend.** With those twirls, a group turns `60 − 2a`, and only `a` sets it. With a = 15, each
  group turns 30°, so six groups make a half turn (the caption "6번 회전"). That holds whether the
  chord is 15+15 (c = 210) or 15+45 (c = 180), and both bend the same way. `b` only changes the
  rhythm inside the chord. In the pad, the 15+15 bend is `15 15t 210 (15t 15t 210)*5`.

The shape library has built-ins for these: the **Curves**, **Pseudo curves** and **Triplet chords**
categories (the Straight runs category, Twirl ladder and 15° forward run, was dropped 2026-12-05 as not needed), each repeated to one half turn. The 15+15 bend is not among them (see SKILL.md, Shape-library twirl
masks), so build it with the angle pad.
- **By hand:** you have to keep the 240 sum and find a twirl pattern that is not obvious. The bend
  rule (`60 − 2a`) is not written anywhere in the video.
