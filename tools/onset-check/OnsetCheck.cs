// Offline check for AudioOnsets (FFT, onset timing, pitch) — no game needed:
//   mcs -out:/tmp/oc.exe tools/onset-check/OnsetCheck.cs Sapphire/Util/AudioOnsets.cs && mono /tmp/oc.exe
// Prints the stats and ALL PASS, or each failure. `mono /tmp/oc.exe song.wav` lists a real song's
// onsets instead (16-bit PCM; `ffmpeg -i song.ogg -ac 1 song.wav`).
using System; using System.Collections.Generic; using System.IO; using Sapphire;
static class T {
  static int fails = 0;
  static void Check(bool c, string m) { if (!c) { fails++; Console.WriteLine("FAIL " + m); } }

  static void Main(string[] args) {
    if (args.Length > 0) { Dump(args[0]); return; }
    FftMatchesDft();
    Synthetic(0.0f, "clean");
    Synthetic(0.03f, "noisy");
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    Environment.Exit(fails == 0 ? 0 : 1);
  }

  static void FftMatchesDft() {
    int n = 64; var rnd = new Random(1);
    var re = new float[n]; var im = new float[n];
    for (int i = 0; i < n; i++) { re[i] = (float)rnd.NextDouble() - 0.5f; im[i] = (float)rnd.NextDouble() - 0.5f; }
    var r0 = (float[])re.Clone(); var i0 = (float[])im.Clone();
    new AudioOnsets.FftPlan(n).Run(re, im);
    double worst = 0;
    for (int k = 0; k < n; k++) {
      double sr = 0, si = 0;
      for (int t = 0; t < n; t++) { double a = -2 * Math.PI * k * t / n; sr += r0[t] * Math.Cos(a) - i0[t] * Math.Sin(a); si += r0[t] * Math.Sin(a) + i0[t] * Math.Cos(a); }
      worst = Math.Max(worst, Math.Abs(sr - re[k]) + Math.Abs(si - im[k]));
    }
    Check(worst < 1e-3, "FFT vs DFT error " + worst);
  }

  struct Ev { public float T; public float Hz; public int Kind; }

  // 40 s at 44.1 kHz: drum hits, loud tones and soft tones over a sustained chord and noise.
  static void Synthetic(float noise, string name) {
    const int rate = 44100; int len = rate * 40;
    var x = new float[len]; var rnd = new Random(7);
    for (int i = 0; i < len; i++) {
      double t = (double)i / rate;
      x[i] = (float)(noise * (rnd.NextDouble() * 2 - 1)
           + 0.05 * (Math.Sin(2 * Math.PI * 130.81 * t) + Math.Sin(2 * Math.PI * 164.81 * t) + Math.Sin(2 * Math.PI * 196.0 * t)));
    }
    var evs = new List<Ev>();
    double at = 0.7;
    while (at < 38.5) {
      int kind = rnd.Next(3);
      float hz = kind == 0 ? 0f : (float)(220.0 * Math.Pow(2.0, rnd.Next(25) / 12.0));
      int s0 = (int)(at * rate);
      for (int i = 0; i < rate; i++) {
        int s = s0 + i; if (s >= len) break;
        double t = (double)i / rate;
        double v;
        if (kind == 0) v = 0.6 * (rnd.NextDouble() * 2 - 1) * Math.Exp(-t / 0.012);
        else {
          double amp = (kind == 1 ? 0.35 : 0.12) * Math.Min(1.0, t / 0.003) * Math.Exp(-t / 0.35);
          v = 0;
          for (int h = 1; h <= 5; h++) v += amp / h * Math.Sin(2 * Math.PI * hz * h * t);
        }
        x[s] += (float)v;
      }
      evs.Add(new Ev { T = (float)at, Hz = hz, Kind = kind });
      at += 0.18 + rnd.NextDouble() * 0.45;
    }

    var sw = System.Diagnostics.Stopwatch.StartNew();
    var on = AudioOnsets.Detect(x, rate);
    double ms = sw.Elapsed.TotalMilliseconds;

    // AudioAnalysis hands Detect a copy it already decimated by 2; that must change nothing.
    var half = new float[len / 2];
    for (int i = 0; i < half.Length; i++) half[i] = (x[2 * i] + x[2 * i + 1]) / 2f;
    var on2 = AudioOnsets.Detect(half, rate / 2);
    bool same = on2.Length == on.Length;
    for (int i = 0; same && i < on.Length; i++) same = on[i].Time == on2[i].Time && on[i].Hz == on2[i].Hz;
    Check(same, name + " pre-decimated input gives the same onsets");

    int hit = 0, within5 = 0, precise = 0, pitched = 0, pitchOk = 0, softHit = 0, soft = 0, drums = 0, drumsBare = 0;
    var errs = new List<double>();
    var used = new bool[on.Length];
    foreach (var e in evs) {
      if (e.Kind == 2) soft++;
      int i = AudioOnsets.LowerBound(on, e.T - 0.03f), best = -1;
      for (; i < on.Length && on[i].Time <= e.T + 0.03f; i++)
        if (best < 0 || Math.Abs(on[i].Time - e.T) < Math.Abs(on[best].Time - e.T)) best = i;
      if (best < 0) continue;
      hit++; used[best] = true; if (e.Kind == 2) softHit++;
      double err = (on[best].Time - e.T) * 1000.0;
      if (on[best].Precise) { precise++; errs.Add(err); if (Math.Abs(err) <= 5.0) within5++; }
      if (Environment.GetEnvironmentVariable("OCDBG") != null && Math.Abs(err) > 5.0) Console.WriteLine("  late/early k" + e.Kind + " at " + e.T.ToString("0.000") + " err " + err.ToString("0.0") + (on[best].Precise ? " P" : ""));
      if (e.Hz <= 0f) { drums++; if (on[best].Hz <= 0f) drumsBare++; }
      if (e.Hz > 0f) {
        pitched++;
        if (on[best].Hz > 0f && Math.Abs(1200.0 * Math.Log(on[best].Hz / e.Hz, 2.0)) <= 50.0) pitchOk++;
      }
    }
    int extra = 0; for (int q = 0; q < used.Length; q++) if (!used[q]) { extra++; if (Environment.GetEnvironmentVariable("OCDBG") != null && extra < 40) Console.WriteLine("  extra " + on[q].Time.ToString("0.000") + " s=" + on[q].Strength.ToString("0.00") + (on[q].Precise ? " P" : "")); }
    if (Environment.GetEnvironmentVariable("OCDBG") != null) foreach (var e in evs) if (e.T < 4) Console.WriteLine("  ev " + e.T.ToString("0.000") + " k" + e.Kind);
    errs.Sort((a, b) => Math.Abs(a).CompareTo(Math.Abs(b)));
    double medAbs = errs.Count > 0 ? Math.Abs(errs[errs.Count / 2]) : 999, p90 = errs.Count > 0 ? Math.Abs(errs[(int)(errs.Count * 0.9)]) : 999;
    double bias = 0; foreach (var e in errs) bias += e; bias /= Math.Max(1, errs.Count);
    Console.WriteLine(string.Format("{0}: {1} events, {2} onsets in {3:0} ms | recall {4:P0} (soft {5:P0}) extra {6} | precise {7:P0} | |err| median {8:0.0} p90 {9:0.0} bias {10:+0.0;-0.0} ms, ≤5ms {11:P0} | pitch {12:P0}, drums unpitched {13:P0}",
      name, evs.Count, on.Length, ms, hit / (double)evs.Count, softHit / (double)Math.Max(1, soft), extra,
      precise / (double)Math.Max(1, hit), medAbs, p90, bias, within5 / (double)Math.Max(1, precise), pitchOk / (double)Math.Max(1, pitched), drumsBare / (double)Math.Max(1, drums)));
    Check(hit >= evs.Count * 0.95, name + " recall");
    Check(extra <= evs.Count * 0.05, name + " false onsets " + extra);
    Check(within5 >= precise * 0.9, name + " timing within 5 ms");
    Check(precise >= hit * 0.8, name + " precise share");
    Check(pitchOk >= pitched * 0.85, name + " pitch within 50 cents");
    Check(drumsBare >= drums * 0.8, name + " drum hits read as unpitched");
  }

  static void Dump(string path) {
    var b = File.ReadAllBytes(path);
    int ch = BitConverter.ToInt16(b, 22), rate = BitConverter.ToInt32(b, 24), p = 12;
    while (p + 8 <= b.Length && System.Text.Encoding.ASCII.GetString(b, p, 4) != "data") p += 8 + BitConverter.ToInt32(b, p + 4);
    int n = (b.Length - p - 8) / 2 / ch; var x = new float[n];
    for (int i = 0; i < n; i++) { float s = 0; for (int c = 0; c < ch; c++) s += BitConverter.ToInt16(b, p + 8 + 2 * (i * ch + c)) / 32768f; x[i] = s / ch; }
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var on = AudioOnsets.Detect(x, rate);
    int pr = 0, pit = 0; foreach (var o in on) { if (o.Precise) pr++; if (o.Hz > 0) pit++; }
    Console.WriteLine(on.Length + " onsets over " + (n / (double)rate).ToString("0.0") + " s in " + sw.ElapsedMilliseconds + " ms; precise " + pr + ", pitched " + pit);
    for (int i = 0; i < on.Length && i < 40; i++)
      Console.WriteLine(string.Format("{0,9:0.0000}  {1,5:0.00}  {2}  {3}", on[i].Time, on[i].Strength, on[i].Precise ? "P" : " ", AudioOnsets.NoteName(on[i].Hz)));
  }
}
