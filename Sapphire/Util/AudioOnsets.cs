using System;
using System.Collections.Generic;

namespace Sapphire
{
    internal struct Onset
    {
        public float Time;      // seconds into the song file
        public float Strength;  // novelty; 1 = the song's 90th-percentile onset
        public float Hz;        // dominant pitch of what started here; 0 = unpitched
        public bool Precise;    // timed from a 1 ms attack search, not from the FFT frame
    }

    /* Every onset in the song, with a pitch where there is one.

       Pure C# with no Unity reference: it runs on AudioAnalysis's worker thread, and offline
       under plain Mono (tools/onset-check), which is where its timing and pitch are checked
       against synthetic notes.

       DETECTION is log-magnitude spectral flux. Energy flux alone — what the 10 ms envelope
       gives — misses a soft or pitched note under a loud mix: the total barely moves while a
       handful of bins jump. Spectral flux sums every bin from 40 Hz up, so it is the broadband
       detector too; a separate energy-flux term was tried and dropped, because a log energy
       ratio is scale-free and two partials beating inside one bin read as an attack every beat
       period (a steady chord fired one every 32 ms in the offline check).

       TIMING is not the FFT frame. A 46 ms window puts the flux peak anywhere from the attack
       itself (a sustained step) to ~15 ms before it (a click, which peaks where the Hann slope is
       steepest), so the frame alone cannot do better than about ±8 ms. The peak only says WHERE
       to look; a 1 ms-hop RMS envelope then finds the steepest rise inside the frame's reach and
       walks back down it to the foot, as FindOnset does at 10 ms. When there is no broadband
       rise to find (a soft note masked in a loud mix) the frame estimate stands and the onset is
       marked imprecise. */
    internal static class AudioOnsets
    {
        internal const int N = 1024, Hop = 128;          // ~46 ms / ~5.8 ms at 22.05 kHz
        private const float MedianSec = 0.6f;            // half-width of the adaptive threshold
        private const float Delta = 0.9f;                // novelty above the local median (mean nv = 2)
        private const float LocalFloor = 0.03f;          // ... and this share of the loudest within ±1.5 s
        private const float MinGapSec = 0.025f;
        private const float RiseMin = 0.35f;             // ln rise over 2 ms that counts as an attack
        private const float BackFrac = 0.2f;             // FindOnset's foot rule
        private const float PitchLo = 65.41f, PitchHi = 2093f;   // C2..C7
        private const float PitchSalience = 5f;        // best harmonic sum over the grid's mean

        internal static Onset[] Detect(float[] mono, int rate, Action<float> progress = null)
        {
            if (mono == null || rate <= 0) return new Onset[0];
            // Decimate to ~22 kHz: nothing above 11 kHz says anything about where a note starts,
            // and it halves the FFT work. A boxcar is enough of a filter for that.
            int D = Math.Max(1, rate / 22050);
            float sr = rate / (float)D;
            int n = mono.Length / D;
            var x = D == 1 ? mono : new float[n];   // AudioAnalysis hands it over decimated already
            for (int i = 0, j = 0; D > 1 && i < n; i++)
            {
                float s = 0f;
                for (int k = 0; k < D; k++) s += mono[j++];
                x[i] = s / D;
            }
            int frames = n >= N ? (n - N) / Hop + 1 : 0;
            if (frames < 16) return new Onset[0];

            var plan = new FftPlan(N);
            var win = new float[N];
            for (int i = 0; i < N; i++) win[i] = 0.5f - 0.5f * (float)Math.Cos(2.0 * Math.PI * i / N);
            int half = N / 2;
            int kLo = Math.Max(1, (int)Math.Ceiling(40f * N / sr));
            var sf = new float[frames];
            var re = new float[N]; var im = new float[N];
            var prevL = new float[half]; var la = new float[half]; var lb = new float[half];
            bool havePrev = false;

            // Two real frames per complex FFT: frame f in the real part, f+1 in the imaginary.
            for (int f = 0; f < frames; f += 2)
            {
                bool two = f + 1 < frames;
                int a0 = f * Hop, b0 = (f + 1) * Hop;
                for (int i = 0; i < N; i++)
                {
                    re[i] = x[a0 + i] * win[i];
                    im[i] = two ? x[b0 + i] * win[i] : 0f;
                }
                plan.Run(re, im);
                for (int k = kLo; k < half; k++)
                {
                    float zr = re[k], zi = im[k], yr = re[N - k], yi = im[N - k];
                    la[k] = (float)Math.Log(1.0 + 0.5 * Math.Sqrt((zr + yr) * (zr + yr) + (zi - yi) * (zi - yi)));
                    lb[k] = (float)Math.Log(1.0 + 0.5 * Math.Sqrt((zi + yi) * (zi + yi) + (zr - yr) * (zr - yr)));
                }
                Flux(f, la, prevL, ref havePrev, sf, kLo, half);
                if (two) Flux(f + 1, lb, prevL, ref havePrev, sf, kLo, half);
                if (progress != null && (f & 1023) == 0) progress(0.8f * f / frames);
            }

            double msf = 0.0;
            for (int f = 0; f < frames; f++) msf += sf[f];
            msf = Math.Max(1e-9, msf / frames);
            var nv = new float[frames];
            for (int f = 0; f < frames; f++) nv[f] = (float)(2.0 * sf[f] / msf);

            float hopSec = Hop / sr;
            var med = RunningMedian(nv, Math.Max(4, (int)Math.Round(MedianSec / hopSec)));
            var loud = RunningMax(nv, Math.Max(4, (int)Math.Round(1.5f / hopSec)));
            int gap = Math.Max(1, (int)Math.Round(MinGapSec / hopSec));
            var peaks = new List<int>();
            for (int f = 1; f < frames - 1; f++)
            {
                float v = nv[f];
                if (v < med[f] + Delta || v < loud[f] * LocalFloor) continue;
                bool isMax = true;
                for (int j = 1; j <= 3 && isMax; j++)
                {
                    if (f - j >= 0 && nv[f - j] >= v) isMax = false;
                    if (f + j < frames && nv[f + j] > v) isMax = false;
                }
                if (!isMax) continue;
                if (peaks.Count > 0 && f - peaks[peaks.Count - 1] < gap)
                {
                    if (v > nv[peaks[peaks.Count - 1]]) peaks[peaks.Count - 1] = f;
                    continue;
                }
                peaks.Add(f);
            }
            if (progress != null) progress(0.85f);

            var fine = FineEnvelope(x, sr, out int fHop);
            var outv = new Onset[peaks.Count];
            for (int p = 0; p < peaks.Count; p++)
            {
                int f = peaks[p];
                float y0 = nv[f - 1], y1 = nv[f], y2 = nv[f + 1];
                float den = y0 - 2f * y1 + y2;
                float df = Math.Abs(den) > 1e-9f ? Clamp(0.5f * (y0 - y2) / den, -0.5f, 0.5f) : 0f;
                // The moment frame f-1 → f changed: the attack lies from here to half a window later.
                float tc = ((f + df - 0.5f) * Hop + half) / sr;
                bool precise;
                float t = Refine(fine, fHop, sr, tc, tc + half / sr, out precise);
                if (!precise) t = tc + half * 0.5f / sr;
                outv[p] = new Onset { Time = t, Strength = y1, Precise = precise };
            }
            // Refinement can reorder two near onsets; the list must stay sorted for lookups.
            Array.Sort(outv, (u, v) => u.Time.CompareTo(v.Time));

            var buf = new float[outv.Length];
            for (int i = 0; i < outv.Length; i++) buf[i] = outv[i].Strength;
            Array.Sort(buf);
            float p90 = buf.Length > 0 ? Math.Max(1e-6f, buf[Math.Min(buf.Length - 1, (int)(buf.Length * 0.9f))]) : 1f;
            for (int i = 0; i < outv.Length; i++)
            {
                outv[i].Strength /= p90;
                outv[i].Hz = PitchAt(x, sr, outv[i].Time, plan, win);
                if (progress != null && (i & 255) == 0) progress(0.85f + 0.15f * i / Math.Max(1, outv.Length));
            }
            return outv;
        }

        // Half-wave rectified log-magnitude flux against a 3-bin max of the previous frame, so
        // vibrato does not read as a stream of onsets.
        private static void Flux(int f, float[] l, float[] prevL, ref bool havePrev, float[] sf, int kLo, int half)
        {
            if (havePrev)
            {
                float s = 0f;
                for (int k = kLo; k < half; k++)
                {
                    float m = prevL[k];
                    if (k > kLo && prevL[k - 1] > m) m = prevL[k - 1];
                    if (k + 1 < half && prevL[k + 1] > m) m = prevL[k + 1];
                    float d = l[k] - m;
                    if (d > 0f) s += d;
                }
                sf[f] = s;
            }
            Array.Copy(l, prevL, half);
            havePrev = true;
        }

        /* RMS over 3 ms every 1 ms, of the first DIFFERENCE. A 3 ms window is shorter than one
           cycle of a bass note, so the plain RMS ripples at twice its frequency and the attack
           search chased the ripple; differencing (+6 dB/octave) takes the bass out of it while a
           transient, broadband by nature, keeps nearly all of its edge. */
        private static float[] FineEnvelope(float[] x, float sr, out int hop)
        {
            hop = Math.Max(1, (int)Math.Round(sr / 1000f));
            int w = hop * 3;
            int m = x.Length > w ? (x.Length - w) / hop + 1 : 0;
            var e = new float[m];
            for (int j = 0; j < m; j++)
            {
                double acc = 0.0;
                int a = j * hop;
                for (int i = a == 0 ? 1 : 0; i < w; i++) { float v = x[a + i] - x[a + i - 1]; acc += v * v; }
                e[j] = (float)Math.Sqrt(acc / w);
            }
            return e;
        }

        /* The steepest 2 ms rise between `from` and `to` (plus a few ms either side), walked back
           to a fifth of the way up the attack. */
        private static float Refine(float[] e, int hop, float sr, float from, float to, out bool precise)
        {
            precise = false;
            float hs = hop / sr;
            const int Lag = 2;
            int a = Math.Max(Lag, (int)Math.Floor((from - 0.006f) / hs));
            int b = Math.Min(e.Length - 1, (int)Math.Ceiling((to + 0.004f) / hs));
            if (b <= a) return from;
            // Steepest in AMPLITUDE, not in ratio: two partials beating nearly to silence make a
            // bigger log ratio than a drum hit over them, and the search locked onto the beat.
            int best = -1; float bestD = 0f;
            for (int j = a; j <= b; j++)
            {
                float d = e[j] - e[j - Lag];
                if (d > bestD) { bestD = d; best = j; }
            }
            if (best < 0 || Math.Log(e[best] + 1e-6) - Math.Log(e[best - Lag] + 1e-6) < RiseMin) return from;
            float top = 0f;
            int topEnd = Math.Min(e.Length, best + 30);
            for (int j = best; j < topEnd; j++) if (e[j] > top) top = e[j];
            // The attack's own valley: walk back only while still descending. A bump in the
            // background just before (two partials beating) is not part of this attack.
            int valley = best;
            while (valley > Math.Max(1, best - 15) && e[valley - 1] < e[valley]) valley--;
            // A fifth of the way up from that valley, not from silence: over a sustained bed
            // "a fifth of the top" is never reached and the walk ran the full 15 ms.
            float foot = e[valley] + (top - e[valley]) * BackFrac;
            int k = best;
            while (k > valley && e[k - 1] > foot) k--;
            precise = true;
            // Window k is the first already holding a fifth of the attack; the 0.5 hop is the bias
            // the offline check measured against known attacks.
            return (k + 0.5f) * hs;
        }

        /* Pitch of what STARTED here: the magnitude spectrum just after the attack minus the one
           just before, so a sustained chord under a melody note cancels instead of winning. A
           harmonic sum (1/h weights, which keeps the octave below from collecting the truth's
           even harmonics) over a 1/8-semitone grid picks f0; the strongest harmonic's peak, found
           by a parabola on log magnitude, then pins it to a fraction of a bin. */
        private static float PitchAt(float[] x, float sr, float t, FftPlan plan, float[] win)
        {
            int half = N / 2;
            int sa = (int)(t * sr);
            int fa = sa + (int)(0.005f * sr);
            int fb = sa - N - Hop;
            if (fb < 0 || fa + N > x.Length) return 0f;
            var re = new float[N]; var im = new float[N];
            for (int i = 0; i < N; i++) { re[i] = x[fa + i] * win[i]; im[i] = x[fb + i] * win[i]; }
            plan.Run(re, im);
            var m = new float[half];
            for (int k = 1; k < half; k++)
            {
                float zr = re[k], zi = im[k], yr = re[N - k], yi = im[N - k];
                float ma = (float)Math.Sqrt(((zr + yr) * (zr + yr) + (zi - yi) * (zi - yi)) * 0.25f);
                float mb = (float)Math.Sqrt(((zi + yi) * (zi + yi) + (zr - yr) * (zr - yr)) * 0.25f);
                m[k] = ma > mb ? ma - mb : 0f;
            }
            float binHz = sr / N;
            int steps = (int)Math.Round(12.0 * 8.0 * Math.Log(PitchHi / PitchLo, 2.0));
            var score = new float[steps + 1];
            double sum = 0.0;
            int bi = 0;
            for (int g = 0; g <= steps; g++)
            {
                float f0 = PitchLo * (float)Math.Pow(2.0, g / 96.0);
                float s = 0f;
                for (int h = 1; h <= 6; h++)
                {
                    float fb2 = h * f0 / binHz;
                    if (fb2 >= half - 2) break;
                    int i0 = (int)fb2; float fr = fb2 - i0;
                    s += (m[i0] * (1f - fr) + m[i0 + 1] * fr) / h;
                }
                score[g] = s; sum += s;
                if (s > score[bi]) bi = g;
            }
            double mean = sum / (steps + 1);
            if (mean <= 1e-9 || score[bi] < PitchSalience * mean) return 0f;
            float est = PitchLo * (float)Math.Pow(2.0, bi / 96.0);

            // Pin to the strongest harmonic's interpolated peak.
            int bestH = 1, bestK = -1; float bestM = 0f;
            for (int h = 1; h <= 6; h++)
            {
                int k = (int)Math.Round(h * est / binHz);
                if (k < 2 || k >= half - 2) break;
                int kk = k;
                if (m[k - 1] > m[kk]) kk = k - 1;
                if (m[k + 1] > m[kk]) kk = k + 1;
                if (m[kk] > bestM) { bestM = m[kk]; bestK = kk; bestH = h; }
            }
            if (bestK < 2 || bestM <= 0f) return est;
            double l0 = Math.Log(m[bestK - 1] + 1e-9), l1 = Math.Log(m[bestK] + 1e-9), l2 = Math.Log(m[bestK + 1] + 1e-9);
            double dd = l0 - 2.0 * l1 + l2;
            double off = Math.Abs(dd) > 1e-12 ? 0.5 * (l0 - l2) / dd : 0.0;
            if (off < -0.5 || off > 0.5) off = 0.0;
            return (float)((bestK + off) * binHz / bestH);
        }

        internal static string NoteName(float hz)
        {
            if (hz <= 0f) return "";
            int midi = (int)Math.Round(69.0 + 12.0 * Math.Log(hz / 440.0, 2.0));
            if (midi < 0 || midi > 127) return "";
            return Names[midi % 12] + (midi / 12 - 1);
        }

        private static readonly string[] Names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

        // Index of the first onset at or after t (onsets sorted by Time).
        internal static int LowerBound(Onset[] o, float t)
        {
            int lo = 0, hi = o.Length;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (o[mid].Time < t) lo = mid + 1; else hi = mid; }
            return lo;
        }

        // Strided sample of the window, as AudioAnalysis.RunningMedian: exact medians are not worth it.
        private static float[] RunningMedian(float[] v, int halfW)
        {
            int n = v.Length;
            var outv = new float[n];
            int step = Math.Max(1, halfW / 16);
            var buf = new List<float>(48);
            for (int i = 0; i < n; i++)
            {
                buf.Clear();
                int a = Math.Max(0, i - halfW), b = Math.Min(n, i + halfW + 1);
                for (int j = a; j < b; j += step) buf.Add(v[j]);
                buf.Sort();
                outv[i] = buf.Count > 0 ? buf[buf.Count / 2] : 0f;
            }
            return outv;
        }

        // Exact sliding max over [i-halfW, i+halfW] (monotonic deque): a strided sample, fine for
        // the median, skips the very peaks a max exists to see.
        private static float[] RunningMax(float[] v, int halfW)
        {
            int n = v.Length;
            var outv = new float[n];
            var dq = new int[n];
            int head = 0, tail = 0, next = 0;
            for (int i = 0; i < n; i++)
            {
                for (int hi = Math.Min(n - 1, i + halfW); next <= hi; next++)
                {
                    while (tail > head && v[dq[tail - 1]] <= v[next]) tail--;
                    dq[tail++] = next;
                }
                while (dq[head] < i - halfW) head++;
                outv[i] = v[dq[head]];
            }
            return outv;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

        // Iterative radix-2 FFT, forward, in place. One plan per thread: the tables are not shared.
        internal sealed class FftPlan
        {
            private readonly int _n;
            private readonly int[] _rev;
            private readonly float[] _cos, _sin;

            internal FftPlan(int n)
            {
                _n = n;
                int bits = 0;
                while ((1 << bits) < n) bits++;
                _rev = new int[n];
                for (int i = 0; i < n; i++)
                {
                    int r = 0;
                    for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                    _rev[i] = r;
                }
                _cos = new float[n / 2]; _sin = new float[n / 2];
                for (int k = 0; k < n / 2; k++)
                {
                    _cos[k] = (float)Math.Cos(2.0 * Math.PI * k / n);
                    _sin[k] = (float)Math.Sin(2.0 * Math.PI * k / n);
                }
            }

            internal void Run(float[] re, float[] im)
            {
                int n = _n;
                for (int i = 0; i < n; i++)
                {
                    int j = _rev[i];
                    if (j > i)
                    {
                        float t = re[i]; re[i] = re[j]; re[j] = t;
                        t = im[i]; im[i] = im[j]; im[j] = t;
                    }
                }
                for (int size = 2; size <= n; size <<= 1)
                {
                    int h = size >> 1, step = n / size;
                    for (int i = 0; i < n; i += size)
                        for (int j = 0, k = 0; j < h; j++, k += step)
                        {
                            float wr = _cos[k], wi = -_sin[k];
                            int a = i + j, b = a + h;
                            float xr = re[b] * wr - im[b] * wi;
                            float xi = re[b] * wi + im[b] * wr;
                            re[b] = re[a] - xr; im[b] = im[a] - xi;
                            re[a] += xr; im[a] += xi;
                        }
                }
            }
        }
    }
}
