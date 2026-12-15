using System;
using System.Collections.Generic;
using System.Linq;

namespace Dandi
{
    /// <summary>음 높이 기록 (10ms마다 한 칸, 0 = 소리 없음/숨소리)</summary>
    class PitchTrack
    {
        public const int Hop = 441;          // 10ms
        public double[] F0;                  // Hz
        public double[] Rms;                 // 칸마다 소리 크기
        public int Frames => F0.Length;
        public double F0At(double sample)
        {
            double f = sample / Hop; int i = (int)Math.Floor(f);
            if (i < 0) i = 0; if (i >= Frames - 1) return Frames > 0 ? F0[Frames - 1] : 0;
            double a = F0[i], b = F0[i + 1];
            if (a > 0 && b > 0) return a + (b - a) * (f - i);
            return (f - i) < 0.5 ? a : b;
        }
        public bool VoicedAt(double sample) => F0At(sample) > 0;
    }

    static class Dsp
    {
        public const int SR = Wav.SR;
        public static readonly string[] NoteNames = { "도(C)", "도#(C#)", "레(D)", "레#(D#)", "미(E)", "파(F)", "파#(F#)", "솔(G)", "솔#(G#)", "라(A)", "라#(A#)", "시(B)" };
        public static readonly string[] NoteShort = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        public static readonly int[] Major = { 0, 2, 4, 5, 7, 9, 11 }, Minor = { 0, 2, 3, 5, 7, 8, 10 }, Chromatic = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };

        public static float Interp(float[] x, double pos)
        {
            if (pos <= 0) return x.Length > 0 && pos > -1 ? x[0] * (float)(1 + pos) : 0;
            int i = (int)pos; if (i >= x.Length - 1) return i == x.Length - 1 ? x[i] : 0;
            float f = (float)(pos - i); return x[i] + (x[i + 1] - x[i]) * f;
        }
        public static double Midi(double hz) => 69 + 12 * Math.Log(hz / 440.0, 2);
        public static double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12.0);
        public static string NoteName(double midi) { int m = (int)Math.Round(midi); return NoteShort[((m % 12) + 12) % 12] + (m / 12 - 1); }
        public static double Db(double a) => 20 * Math.Log10(Math.Max(a, 1e-9));
        public static double FromDb(double d) => Math.Pow(10, d / 20);

        // ───────────── 음 높이 찾기 (YIN) ─────────────
        public static PitchTrack Yin(float[] x, double minHz = 65, double maxHz = 1000)
        {
            // 1/4로 줄여서(11025Hz) 빠르게 계산
            var lp = (float[])x.Clone();
            var b1 = Biquad.LowPass(4000, 0.7); var b2 = Biquad.LowPass(4000, 0.7);
            for (int i = 0; i < lp.Length; i++) lp[i] = b2.Run(b1.Run(lp[i]));
            int D = 4, n = lp.Length / D; var ds = new float[n];
            for (int i = 0; i < n; i++) ds[i] = lp[i * D];
            double sr = SR / (double)D;
            int W = 256, tMin = Math.Max(2, (int)(sr / maxHz)), tMax = (int)(sr / minHz) + 1;
            int frames = x.Length / PitchTrack.Hop + 1;
            var f0 = new double[frames]; var rms = new double[frames];
            var d = new double[tMax + 2];
            double maxRms = 1e-9;
            for (int fi = 0; fi < frames; fi++)
            {
                int c = fi * PitchTrack.Hop / D, s = c - W / 2;
                double e = 0; int cnt = 0;
                for (int j = Math.Max(0, s); j < Math.Min(n, s + W); j++) { e += ds[j] * ds[j]; cnt++; }
                rms[fi] = cnt > 0 ? Math.Sqrt(e / cnt) : 0; if (rms[fi] > maxRms) maxRms = rms[fi];
            }
            double gate = Math.Max(0.004, maxRms * FromDb(-38));
            for (int fi = 0; fi < frames; fi++)
            {
                if (rms[fi] < gate) continue;
                int c = fi * PitchTrack.Hop / D, s = c - (W + tMax) / 2;
                if (s < 0) s = 0; if (s + W + tMax >= n) { s = n - W - tMax - 1; if (s < 0) continue; }
                for (int t = 1; t <= tMax; t++)
                {
                    double sum = 0;
                    for (int j = 0; j < W; j++) { double q = ds[s + j] - ds[s + j + t]; sum += q * q; }
                    d[t] = sum;
                }
                double run = 0; d[0] = 1;
                for (int t = 1; t <= tMax; t++) { run += d[t]; d[t] = run > 0 ? d[t] * t / run : 1; }
                int best = -1;
                for (int t = tMin; t < tMax; t++)
                    if (d[t] < 0.15) { while (t + 1 < tMax && d[t + 1] < d[t]) t++; best = t; break; }
                if (best < 0)
                {
                    double mv = 1; for (int t = tMin; t < tMax; t++) if (d[t] < mv) { mv = d[t]; best = t; }
                    if (mv > 0.3) best = -1;
                }
                if (best <= 0) continue;
                double tau = best;
                if (best > 1 && best < tMax - 1)
                {
                    double a = d[best - 1], b = d[best], cc = d[best + 1], den = a - 2 * b + cc;
                    if (Math.Abs(den) > 1e-12) tau = best + 0.5 * (a - cc) / den;
                }
                f0[fi] = sr / tau;
            }
            // 튀는 값 정리: 혼자 떨어진 칸 지우기, 옥타브 실수 바로잡기, 5칸 가운데값
            var g = (double[])f0.Clone();
            for (int i = 1; i < frames - 1; i++) if (f0[i] > 0 && f0[i - 1] == 0 && f0[i + 1] == 0) g[i] = 0;
            var h = (double[])g.Clone();
            for (int i = 0; i < frames; i++)
            {
                if (g[i] <= 0) continue;
                var w = new List<double>();
                for (int k = Math.Max(0, i - 4); k <= Math.Min(frames - 1, i + 4); k++) if (g[k] > 0) w.Add(g[k]);
                w.Sort(); double med = w[w.Count / 2];
                double r = g[i] / med;
                if (r > 1.8 && r < 2.2) h[i] = g[i] / 2; else if (r > 0.45 && r < 0.56) h[i] = g[i] * 2;
            }
            var o = (double[])h.Clone();
            for (int i = 2; i < frames - 2; i++)
            {
                if (h[i] <= 0) continue;
                var w = new List<double>(); for (int k = i - 2; k <= i + 2; k++) if (h[k] > 0) w.Add(h[k]);
                if (w.Count >= 3) { w.Sort(); o[i] = w[w.Count / 2]; }
            }
            return new PitchTrack { F0 = o, Rms = rms };
        }

        // ───────────── 음 높이 표시점(파형 한 주기마다 한 점) ─────────────
        public static void Marks(float[] x, PitchTrack pt, out List<int> marks, out List<int> periods, out List<bool> voiced)
        {
            marks = new List<int>(); periods = new List<int>(); voiced = new List<bool>();
            int t = 0, N = x.Length, last = -100000;
            while (t < N)
            {
                double f = pt.F0At(t);
                if (f > 0)
                {
                    int T = (int)Math.Round(SR / f);
                    int a = Math.Max(0, t - T / 4), b = Math.Min(N - 1, t + T / 4), m = t; float mv = float.MinValue;
                    for (int i = a; i <= b; i++) if (x[i] > mv) { mv = x[i]; m = i; }
                    if (m < last + T / 2) m = last + T;
                    if (m >= N) break;
                    marks.Add(m); periods.Add(T); voiced.Add(true); last = m; t = m + T;
                }
                else
                {
                    int T = 220; int m = Math.Max(t, last + T / 2);
                    if (m >= N) break;
                    marks.Add(m); periods.Add(T); voiced.Add(false); last = m; t = m + T;
                }
            }
        }

        /// <summary>
        /// TD-PSOLA: 목소리 한 주기 조각을 다시 늘어놓아 음 높이(ratio), 목소리 모양(formant), 길이(outToIn)를 바꿈
        /// </summary>
        public static float[] Psola(float[] x, PitchTrack pt, Func<double, double> ratioAtIn, double formant, TimeMap map, int outLen)
        {
            Marks(x, pt, out var marks, out var periods, out var voiced);
            var y = new float[outLen]; var ws = new float[outLen];
            if (marks.Count == 0) return y;
            double ts = 0; int k = 0;
            while (ts < outLen)
            {
                double ta = map == null ? ts : map.ToIn(ts);
                while (k + 1 < marks.Count && Math.Abs(marks[k + 1] - ta) <= Math.Abs(marks[k] - ta)) k++;
                int c = marks[k], L = periods[k];
                double r = voiced[k] ? Math.Max(0.25, Math.Min(4, ratioAtIn(c))) : 1.0;
                double fr = voiced[k] ? formant : 1.0;
                int o = (int)Math.Round(ts);
                for (int j = -L; j <= L; j++)
                {
                    int oi = o + j; if (oi < 0 || oi >= outLen) continue;
                    float w = (float)(0.5 + 0.5 * Math.Cos(Math.PI * j / (L + 1)));
                    y[oi] += w * Interp(x, c + j * fr); ws[oi] += w;
                }
                ts += Math.Max(16, L / r);
            }
            for (int i = 0; i < outLen; i++) y[i] /= Math.Max(ws[i], 0.12f);
            return y;
        }

        // ───────────── 음정 보정 ─────────────
        public class TuneOptions
        {
            public int Key = 0;               // 0=C
            public int[] Scale = Major;
            public double Strength = 0.8;     // 0~1
            public double RetuneMs = 40;      // 0이면 로봇 소리
            public bool KeepVibrato = true;
            public double Cents = 0;          // 전체 미세 조정
        }

        public static int Snap(double midi, int key, int[] scale)
        {
            int best = (int)Math.Round(midi); double bd = 99;
            for (int m = (int)Math.Floor(midi) - 2; m <= (int)Math.Ceiling(midi) + 2; m++)
            {
                int pc = (((m - key) % 12) + 12) % 12;
                if (Array.IndexOf(scale, pc) < 0) continue;
                double dd = Math.Abs(m - midi); if (dd < bd) { bd = dd; best = m; }
            }
            return best;
        }

        /// <summary>칸마다 몇 반음 올릴지/내릴지 계산 (보정 그래프용으로도 씀)</summary>
        public static double[] TuneShift(PitchTrack pt, TuneOptions o)
        {
            int F = pt.Frames; var midi = new double[F]; var sh = new double[F];
            for (int i = 0; i < F; i++) midi[i] = pt.F0[i] > 0 ? Midi(pt.F0[i]) : 0;
            // 떨림을 살리려면 느린 중심선을 기준으로 음을 고름
            var center = (double[])midi.Clone();
            if (o.KeepVibrato)
            {
                for (int i = 0; i < F; i++)
                {
                    if (midi[i] == 0) continue; double s = 0; int c = 0;
                    for (int k = Math.Max(0, i - 8); k <= Math.Min(F - 1, i + 8); k++) if (midi[k] > 0) { s += midi[k]; c++; }
                    center[i] = s / c;
                }
            }
            int cur = -1000;
            for (int i = 0; i < F; i++)
            {
                if (midi[i] == 0) { cur = -1000; continue; }
                int t = Snap(center[i], o.Key, o.Scale);
                if (cur > -1000 && t != cur && Math.Abs(center[i] - cur) < 0.65) t = cur; // 경계에서 왔다 갔다 막기
                cur = t;
                sh[i] = (t - center[i]) * o.Strength + o.Cents / 100.0;
            }
            // 바뀌는 빠르기(리튠 속도)
            if (o.RetuneMs > 0)
            {
                double a = Math.Exp(-10.0 / o.RetuneMs), v = 0; bool on = false;
                for (int i = 0; i < F; i++)
                {
                    if (midi[i] == 0) { on = false; continue; }
                    if (!on) { v = sh[i]; on = true; } else v = a * v + (1 - a) * sh[i];
                    sh[i] = v;
                }
            }
            return sh;
        }

        public static float[] PitchCorrect(float[] x, TuneOptions o, out double before, out double after)
        {
            var pt = Yin(x); var sh = TuneShift(pt, o);
            before = MeanCents(pt, o.Key, o.Scale);
            var y = Psola(x, pt, s => { double f = s / PitchTrack.Hop; int i = Math.Min(sh.Length - 1, Math.Max(0, (int)f)); return Math.Pow(2, sh[i] / 12); }, 1.0, null, x.Length);
            after = MeanCents(Yin(y), o.Key, o.Scale);
            return y;
        }

        public static float[] Transpose(float[] x, double semis, double formantSemis = 0)
        {
            var pt = Yin(x); double r = Math.Pow(2, semis / 12), fr = Math.Pow(2, formantSemis / 12);
            return Psola(x, pt, s => r, fr, null, x.Length);
        }

        /// <summary>평균 몇 센트(반음=100) 어긋났는지</summary>
        public static double MeanCents(PitchTrack pt, int key, int[] scale)
        {
            double s = 0; int c = 0;
            for (int i = 0; i < pt.Frames; i++)
            {
                if (pt.F0[i] <= 0) continue; double m = Midi(pt.F0[i]);
                s += Math.Abs(m - Snap(m, key, scale)) * 100; c++;
            }
            return c > 0 ? s / c : 0;
        }

        // ───────────── 박자 ─────────────
        public static float[] TimeStretch(float[] x, double speed)
        {
            var pt = Yin(x); int outLen = (int)(x.Length / speed);
            var map = new TimeMap(new double[] { 0, outLen }, new double[] { 0, x.Length });
            return Psola(x, pt, s => 1, 1, map, outLen);
        }

        /// <summary>소리가 새로 시작하는 곳(음절 첫머리) 찾기</summary>
        public static List<int> Onsets(float[] x, PitchTrack pt = null)
        {
            pt = pt ?? Yin(x);
            int F = pt.Frames; var on = new List<int>();
            var db = pt.Rms.Select(v => Db(v)).ToArray();
            double floor = db.Where(v => v > -100).DefaultIfEmpty(-60).OrderBy(v => v).ElementAt(Math.Max(0, (int)(F * 0.1) - 1));
            double peak = db.DefaultIfEmpty(-60).Max();
            double loud = Math.Max(floor + 12, peak - 30);
            int lastOn = -100;
            for (int i = 3; i < F; i++)
            {
                bool hit = false;
                bool v = pt.F0[i] > 0, wasQuiet = pt.F0[i - 1] <= 0 && pt.F0[i - 2] <= 0;
                if (v && wasQuiet && db[i] > loud) hit = true;
                double minPrev = Math.Min(db[i - 1], Math.Min(db[i - 2], db[i - 3]));
                if (!hit && db[i] - minPrev > 9 && db[i] > loud) hit = true;
                if (!hit && v && i > 6 && i + 5 < F)
                {
                    // 이어 부를 때 음이 바뀌는 곳
                    double a = AvgMidi(pt, i - 6, i - 1), b = AvgMidi(pt, i, i + 5);
                    if (a > 0 && b > 0 && Math.Abs(a - b) > 0.8) hit = true;
                }
                if (hit && i - lastOn >= 12) { on.Add(Math.Max(0, i * PitchTrack.Hop - PitchTrack.Hop)); lastOn = i; }
            }
            return on;
        }

        static double AvgMidi(PitchTrack pt, int a, int b)
        {
            double s = 0; int c = 0;
            for (int i = a; i <= b; i++) if (pt.F0[i] > 0) { s += Midi(pt.F0[i]); c++; }
            return c >= (b - a + 1) * 0.6 ? s / c : 0;
        }

        public class QuantizeResult { public int Moved; public double AvgBeforeMs, AvgAfterMs; }

        /// <summary>음 시작점을 박자 칸(격자)에 맞추고 사이를 자연스럽게 늘이고 줄임</summary>
        public static float[] Quantize(float[] x, double bpm, double gridBeats, double strength, double gridStartSec, out QuantizeResult res)
        {
            res = new QuantizeResult();
            var pt = Yin(x); var on = Onsets(x, pt);
            if (on.Count == 0) return (float[])x.Clone();
            double grid = 60.0 / bpm * gridBeats * SR;
            double g0 = gridStartSec < 0 ? on[0] : gridStartSec * SR;
            var ins = new List<double> { 0 }; var outs = new List<double> { 0 };
            double sb = 0, sa = 0; int cnt = 0;
            foreach (var o in on)
            {
                double k = Math.Round((o - g0) / grid), target = g0 + k * grid;
                double moved = o + (target - o) * strength;
                double lastIn = ins[ins.Count - 1], lastOut = outs[outs.Count - 1];
                double di = o - lastIn, dout = moved - lastOut;
                if (dout < 0.03 * SR || di < 0.03 * SR) continue;
                double ratio = dout / di; if (ratio < 0.5 || ratio > 2) continue;
                ins.Add(o); outs.Add(moved);
                sb += Math.Abs(o - target); sa += Math.Abs(moved - target); cnt++;
                if (Math.Abs(moved - o) > SR * 0.005) res.Moved++;
            }
            double shift = outs[outs.Count - 1] - ins[ins.Count - 1];
            int outLen = (int)Math.Max(1, x.Length + shift);
            ins.Add(x.Length); outs.Add(outLen);
            res.AvgBeforeMs = cnt > 0 ? sb / cnt / SR * 1000 : 0; res.AvgAfterMs = cnt > 0 ? sa / cnt / SR * 1000 : 0;
            return Psola(x, pt, s => 1, 1, new TimeMap(outs.ToArray(), ins.ToArray()), outLen);
        }

        /// <summary>평균 몇 ms 박자에서 어긋났는지</summary>
        public static double TimingError(List<int> on, double bpm, double gridBeats)
        {
            if (on.Count == 0) return 0;
            double grid = 60.0 / bpm * gridBeats * SR, g0 = on[0], s = 0;
            foreach (var o in on) { double k = Math.Round((o - g0) / grid); s += Math.Abs(o - (g0 + k * grid)); }
            return s / on.Count / SR * 1000;
        }

        public static float[] Nudge(float[] x, double ms)
        {
            int n = (int)(ms / 1000 * SR); var y = new float[x.Length];
            for (int i = 0; i < y.Length; i++) { int j = i - n; y[i] = j >= 0 && j < x.Length ? x[j] : 0; }
            return y;
        }

        // ───────────── 음색 ─────────────
        public static float[] Eq(float[] x, double lowCut, double lowDb, double midDb, double highDb, double airDb)
        {
            var y = (float[])x.Clone();
            var fs = new List<Biquad>();
            if (lowCut > 20) { fs.Add(Biquad.HighPass(lowCut, 0.707)); fs.Add(Biquad.HighPass(lowCut, 0.707)); }
            if (Math.Abs(lowDb) > 0.05) fs.Add(Biquad.LowShelf(220, lowDb));
            if (Math.Abs(midDb) > 0.05) fs.Add(Biquad.Peak(1500, 0.9, midDb));
            if (Math.Abs(highDb) > 0.05) fs.Add(Biquad.HighShelf(5000, highDb));
            if (Math.Abs(airDb) > 0.05) fs.Add(Biquad.HighShelf(12000, airDb));
            foreach (var f in fs) for (int i = 0; i < y.Length; i++) y[i] = f.Run(y[i]);
            return y;
        }

        public static float[] Compress(float[] x, double threshDb, double ratio, double attackMs = 8, double releaseMs = 120, bool autoMakeup = true)
        {
            var y = new float[x.Length];
            double aA = Math.Exp(-1.0 / (attackMs * SR / 1000)), aR = Math.Exp(-1.0 / (releaseMs * SR / 1000)), env = 0;
            double peakIn = 0, peakOut = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double a = Math.Abs(x[i]); env = a > env ? aA * env + (1 - aA) * a : aR * env + (1 - aR) * a;
                double ed = Db(env), gr = ed > threshDb ? (threshDb + (ed - threshDb) / ratio) - ed : 0;
                y[i] = (float)(x[i] * FromDb(gr));
                peakIn = Math.Max(peakIn, a); peakOut = Math.Max(peakOut, Math.Abs(y[i]));
            }
            if (autoMakeup && peakOut > 1e-6) { float g = (float)Math.Min(4, peakIn / peakOut); for (int i = 0; i < y.Length; i++) y[i] *= g; }
            return y;
        }

        /// <summary>"ㅅ·ㅊ" 같은 날카로운 소리만 줄이기</summary>
        public static float[] DeEss(float[] x, double amountDb)
        {
            var hp = Biquad.HighPass(5500, 0.707); var y = new float[x.Length];
            double env = 0, envAll = 0, a = Math.Exp(-1.0 / (0.003 * SR)), r = Math.Exp(-1.0 / (0.06 * SR));
            for (int i = 0; i < x.Length; i++)
            {
                double h = Math.Abs(hp.Run(x[i])), all = Math.Abs(x[i]);
                env = h > env ? a * env + (1 - a) * h : r * env + (1 - r) * h;
                envAll = all > envAll ? a * envAll + (1 - a) * all : r * envAll + (1 - r) * all;
                double ratio = env / Math.Max(envAll, 1e-6);
                double red = ratio > 0.35 ? Math.Min(amountDb, (ratio - 0.35) * amountDb * 3) : 0;
                y[i] = (float)(x[i] * FromDb(-red));
            }
            return y;
        }

        public static float[] Reverb(float[] x, double room, double damp, double mix, double tailSec = 0)
        {
            int n = x.Length + (int)(tailSec * SR);
            int[] combL = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 }, apL = { 556, 441, 341, 225 };
            var combs = combL.Select(l => new float[l]).ToArray(); var ci = new int[8]; var cf = new float[8];
            var aps = apL.Select(l => new float[l]).ToArray(); var ai = new int[4];
            float fb = (float)(0.7 + 0.28 * room), d1 = (float)(damp * 0.4), d2 = 1 - d1;
            int pre = (int)(0.02 * SR); var preBuf = new float[pre]; int pi = 0;
            var y = new float[n];
            for (int i = 0; i < n; i++)
            {
                float inp = i < x.Length ? x[i] : 0;
                float din = preBuf[pi]; preBuf[pi] = inp * 0.03f; pi = (pi + 1) % pre;
                float acc = 0;
                for (int c = 0; c < 8; c++)
                {
                    float o = combs[c][ci[c]]; cf[c] = o * d2 + cf[c] * d1;
                    combs[c][ci[c]] = din + cf[c] * fb; ci[c] = (ci[c] + 1) % combs[c].Length; acc += o;
                }
                for (int a = 0; a < 4; a++)
                {
                    float b = aps[a][ai[a]]; float o = -acc + b; aps[a][ai[a]] = acc + b * 0.5f; ai[a] = (ai[a] + 1) % aps[a].Length; acc = o;
                }
                y[i] = (float)(inp * (1 - mix * 0.5) + acc * mix * 3);
            }
            return y;
        }

        public static float[] Delay(float[] x, double ms, double feedback, double mix)
        {
            int d = Math.Max(1, (int)(ms / 1000 * SR)); var buf = new float[d]; int p = 0;
            var lp = Biquad.LowPass(5000, 0.7); var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                float o = buf[p]; buf[p] = lp.Run(x[i] + o * (float)feedback); p = (p + 1) % d;
                y[i] = x[i] + o * (float)mix;
            }
            return y;
        }

        /// <summary>두 번 겹쳐 부른 것처럼 두껍게</summary>
        public static float[] Doubler(float[] x, double amount)
        {
            var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                double t = i / (double)SR;
                double d1 = (0.018 + 0.003 * Math.Sin(2 * Math.PI * 0.6 * t)) * SR, d2 = (0.027 + 0.004 * Math.Sin(2 * Math.PI * 0.45 * t + 1)) * SR;
                y[i] = (float)(x[i] + amount * 0.55 * (Interp(x, i - d1) + Interp(x, i - d2)));
            }
            return Normalize(y, Db(Peak(x)));
        }

        public static float[] Gate(float[] x, double threshDb)
        {
            var y = new float[x.Length]; double env = 0, g = 1, th = FromDb(threshDb);
            double a = Math.Exp(-1.0 / (0.002 * SR)), r = Math.Exp(-1.0 / (0.08 * SR)); int hold = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double v = Math.Abs(x[i]); env = v > env ? a * env + (1 - a) * v : r * env + (1 - r) * v;
                double target;
                if (env > th) { target = 1; hold = (int)(0.08 * SR); } else if (hold > 0) { target = 1; hold--; } else target = 0.03;
                g = target > g ? g + (target - g) * 0.01 : g + (target - g) * 0.0006;
                y[i] = (float)(x[i] * g);
            }
            return y;
        }

        public static float Peak(float[] x) { float p = 0; foreach (var v in x) { float a = Math.Abs(v); if (a > p) p = a; } return p; }
        public static float[] Normalize(float[] x, double peakDb)
        {
            float p = Peak(x); var y = (float[])x.Clone(); if (p < 1e-6) return y;
            float g = (float)(FromDb(peakDb) / p); for (int i = 0; i < y.Length; i++) y[i] *= g; return y;
        }
        public static float[] Gain(float[] x, double db) { var y = (float[])x.Clone(); float g = (float)FromDb(db); for (int i = 0; i < y.Length; i++) y[i] *= g; return y; }
        public static float[] Fade(float[] x, double inSec, double outSec)
        {
            var y = (float[])x.Clone(); int a = Math.Min(y.Length, (int)(inSec * SR)), b = Math.Min(y.Length, (int)(outSec * SR));
            for (int i = 0; i < a; i++) y[i] *= i / (float)a;
            for (int i = 0; i < b; i++) y[y.Length - 1 - i] *= i / (float)b;
            return y;
        }
        public static float[] SoftClip(float[] x) { var y = new float[x.Length]; for (int i = 0; i < x.Length; i++) y[i] = (float)Math.Tanh(x[i] * 1.0); return y; }

        /// <summary>두 소리를 더함 (offset: b를 몇 칸 뒤에 놓을지)</summary>
        public static float[] Mix(float[] a, double ga, float[] b, double gb, int offset = 0)
        {
            int n = Math.Max(a.Length, b == null ? 0 : b.Length + offset); var y = new float[n];
            for (int i = 0; i < a.Length; i++) y[i] += (float)(a[i] * ga);
            if (b != null) for (int i = 0; i < b.Length; i++) { int j = i + offset; if (j >= 0 && j < n) y[j] += (float)(b[i] * gb); }
            return y;
        }

        // ───────────── 분석 ─────────────
        static readonly double[] KMaj = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
        static readonly double[] KMin = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };

        public class Analysis
        {
            public double Seconds, PeakDb, VoiceDb, NoiseDb, VoicedRatio;
            public int Key; public bool IsMinor; public double KeyConf;
            public double CentsOff, LowMidi, HighMidi, Bpm, TimingMs; public int Onsets, Clips;
            public string KeyText => Dsp.NoteNames[Key] + (IsMinor ? " 단조(minor)" : " 장조(major)");
        }

        public static Analysis Analyze(float[] x, PitchTrack pt = null)
        {
            pt = pt ?? Yin(x); var a = new Analysis { Seconds = x.Length / (double)SR, PeakDb = Db(Peak(x)) };
            foreach (var v in x) if (Math.Abs(v) > 0.995f) a.Clips++;
            var hist = new double[12]; var mids = new List<double>(); double vs = 0; int vc = 0;
            var quiet = new List<double>();
            for (int i = 0; i < pt.Frames; i++)
            {
                if (pt.F0[i] > 0) { double m = Midi(pt.F0[i]); hist[((int)Math.Round(m) % 12 + 12) % 12] += pt.Rms[i]; mids.Add(m); vs += pt.Rms[i] * pt.Rms[i]; vc++; }
                else quiet.Add(pt.Rms[i]);
            }
            a.VoicedRatio = pt.Frames > 0 ? vc / (double)pt.Frames : 0;
            a.VoiceDb = vc > 0 ? Db(Math.Sqrt(vs / vc)) : -90;
            quiet.Sort(); a.NoiseDb = quiet.Count > 0 ? Db(quiet[quiet.Count / 2]) : -90;
            double best = -9;
            for (int k = 0; k < 12; k++)
                for (int mode = 0; mode < 2; mode++)
                {
                    var prof = mode == 0 ? KMaj : KMin; var p = new double[12];
                    for (int i = 0; i < 12; i++) p[i] = prof[(i - k + 12) % 12];
                    double c = Corr(hist, p); if (c > best) { best = c; a.Key = k; a.IsMinor = mode == 1; }
                }
            a.KeyConf = best;
            a.CentsOff = MeanCents(pt, a.Key, a.IsMinor ? Minor : Major);
            if (mids.Count > 10) { mids.Sort(); a.LowMidi = mids[(int)(mids.Count * 0.05)]; a.HighMidi = mids[(int)(mids.Count * 0.95)]; }
            var on = Onsets(x, pt); a.Onsets = on.Count;
            a.Bpm = EstimateBpm(on);
            a.TimingMs = a.Bpm > 0 ? TimingError(on, a.Bpm, 0.5) : 0;
            return a;
        }

        static double Corr(double[] a, double[] b)
        {
            double ma = a.Average(), mb = b.Average(), s = 0, sa = 0, sb = 0;
            for (int i = 0; i < a.Length; i++) { s += (a[i] - ma) * (b[i] - mb); sa += (a[i] - ma) * (a[i] - ma); sb += (b[i] - mb) * (b[i] - mb); }
            return sa > 0 && sb > 0 ? s / Math.Sqrt(sa * sb) : 0;
        }

        /// <summary>음 시작점 간격으로 빠르기(BPM) 짐작</summary>
        public static double EstimateBpm(List<int> on)
        {
            if (on.Count < 4) return 0;
            double bestBpm = 0, bestScore = -1;
            for (double bpm = 60; bpm <= 180; bpm += 0.5)
            {
                double beat = 60.0 / bpm * SR / 2; // 8분음표 칸
                double score = 0;
                foreach (var o in on)
                {
                    double ph = (o - on[0]) / beat; double d = Math.Abs(ph - Math.Round(ph));
                    score += Math.Cos(2 * Math.PI * d);
                }
                score -= Math.Abs(bpm - 100) * 0.004 * on.Count; // 보통 빠르기 쪽을 조금 더 믿음
                if (score > bestScore) { bestScore = score; bestBpm = bpm; }
            }
            return bestBpm;
        }
    }

    /// <summary>바뀐 시간 → 원래 시간 연결표(구간마다 직선)</summary>
    class TimeMap
    {
        readonly double[] o, i;
        public TimeMap(double[] outPts, double[] inPts) { o = outPts; i = inPts; }
        public double ToIn(double t)
        {
            if (t <= o[0]) return i[0] + (t - o[0]);
            for (int k = 1; k < o.Length; k++)
                if (t <= o[k]) { double f = (t - o[k - 1]) / Math.Max(1e-9, o[k] - o[k - 1]); return i[k - 1] + f * (i[k] - i[k - 1]); }
            return i[i.Length - 1] + (t - o[o.Length - 1]);
        }
    }

    /// <summary>소리 거르개(RBJ 공식)</summary>
    class Biquad
    {
        double b0, b1, b2, a1, a2, z1, z2;
        public float Run(float x) { double y = b0 * x + z1; z1 = b1 * x - a1 * y + z2; z2 = b2 * x - a2 * y; return (float)y; }
        static Biquad Make(double b0, double b1, double b2, double a0, double a1, double a2) => new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
        static double W(double f) => 2 * Math.PI * f / Wav.SR;
        public static Biquad LowPass(double f, double q) { double w = W(f), c = Math.Cos(w), al = Math.Sin(w) / (2 * q); return Make((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al); }
        public static Biquad HighPass(double f, double q) { double w = W(f), c = Math.Cos(w), al = Math.Sin(w) / (2 * q); return Make((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al); }
        public static Biquad Peak(double f, double q, double db) { double A = Math.Pow(10, db / 40), w = W(f), c = Math.Cos(w), al = Math.Sin(w) / (2 * q); return Make(1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A); }
        public static Biquad LowShelf(double f, double db) { double A = Math.Pow(10, db / 40), w = W(f), c = Math.Cos(w), al = Math.Sin(w) / 2 * Math.Sqrt(2), s = 2 * Math.Sqrt(A) * al; return Make(A * ((A + 1) - (A - 1) * c + s), 2 * A * ((A - 1) - (A + 1) * c), A * ((A + 1) - (A - 1) * c - s), (A + 1) + (A - 1) * c + s, -2 * ((A - 1) + (A + 1) * c), (A + 1) + (A - 1) * c - s); }
        public static Biquad HighShelf(double f, double db) { double A = Math.Pow(10, db / 40), w = W(f), c = Math.Cos(w), al = Math.Sin(w) / 2 * Math.Sqrt(2), s = 2 * Math.Sqrt(A) * al; return Make(A * ((A + 1) + (A - 1) * c + s), -2 * A * ((A - 1) + (A + 1) * c), A * ((A + 1) + (A - 1) * c - s), (A + 1) - (A - 1) * c + s, 2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - s); }
    }
}
