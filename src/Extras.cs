using System;
using System.Collections.Generic;
using System.Linq;

namespace Dandi
{
    /// <summary>v0.2.0: 느낌별 음색·한 번 누르기 도우미 (폰 웹앱 dsp.js와 같은 값)</summary>
    static class Extras
    {
        const int SR = Dsp.SR, Hop = PitchTrack.Hop;

        static float[] Run(float[] x, params Biquad[] fs) { var y = (float[])x.Clone(); foreach (var f in fs) for (int i = 0; i < y.Length; i++) y[i] = f.Run(y[i]); return y; }

        public static float[] Saturate(float[] x, double drive, double mix)
        {
            double g = 1 + drive * 8, n = Math.Tanh(g); var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++) y[i] = (float)(x[i] * (1 - mix) + Math.Tanh(x[i] * g) / n * mix);
            return y;
        }
        public static float[] Vibrato(float[] x, double rate, double cents)
        {
            double dep = Math.Max(0, cents) * 0.000578 * SR / (2 * Math.PI * rate), bas = dep + 2; var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++) y[i] = Dsp.Interp(x, i - bas - dep * Math.Sin(2 * Math.PI * rate * i / SR));
            return y;
        }
        public static float[] Breathy(float[] x, double level, double hpHz)
        {
            var hp = Biquad.HighPass(hpHz, 0.7); var lp = Biquad.LowPass(9000, 0.7); var y = new float[x.Length];
            double env = 0, a = Math.Exp(-1 / (0.012 * SR)); uint s = 12345;
            for (int i = 0; i < x.Length; i++)
            {
                env = Math.Max(Math.Abs(x[i]), a * env);
                s ^= s << 13; s ^= s >> 17; s ^= s << 5; double w = s / 4294967296.0 * 2 - 1;
                y[i] = (float)(x[i] + lp.Run(hp.Run((float)w)) * env * level * 3);
            }
            return y;
        }
        static float[] Vinyl(float[] x, double amt)
        {
            var y = (float[])x.Clone(); var lp = Biquad.LowPass(5000, 0.7); uint s = 777;
            for (int i = 0; i < y.Length; i++)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5; double r = s / 4294967296.0;
                y[i] += (float)(lp.Run((float)(r * 2 - 1)) * 0.006 * amt + (r < 0.00012 * amt ? (r * 8000 - 0.5) * 0.25 : 0));
            }
            return y;
        }

        // [이름, 이런 노래에 어울려요, 추천 세기%, 쓰는 효과] — 실제 가수 흉내가 아니라 '분위기' 묶음
        public static readonly (string Name, string Fit, int Rec, string Fx)[] Vibes =
        {
            ("통기타 포크 (허스키·따뜻)", "잔잔한 포크·통기타 노래, 7080 감성, 이야기하듯 부르는 노래", 70, "따뜻한 저음 + 숨 섞인 허스키 + 살짝 배음 + 작은 방 울림"),
            ("맑은 발라드 고음", "고음이 많은 발라드, 드라마 OST, 조용히 시작해 크게 터지는 노래", 70, "맑은 고음 + 공기감 + 톤 살짝 밝게 + 긴 홀 울림"),
            ("트로트 꺾기", "트로트, 세미 트로트, 구성진 옛 가요", 65, "앞으로 나오는 중음 + 떨림 강조 + 짧은 메아리(슬랩백)"),
            ("R&B 부드러움", "R&B, 밤 분위기 노래, 부드러운 고백 노래", 65, "부드러운 저음 + 고음 공기감 + 겹친 목소리 + 매끈한 울림"),
            ("락 거친 톤", "록, 밴드 음악, 소리 지르는 후렴, 응원가", 60, "앰프처럼 거친 배음 + 강한 중음 + 세게 누른 압축"),
            ("라디오 · 옛날 레코드", "옛날 노래 느낌, 레트로 인트로, 회상 장면", 80, "좁은 라디오 소리 + 레코드 지글거림 + 느린 흔들림"),
            ("속삭임 · 어쿠스틱", "조용한 어쿠스틱, 자장가, 카페 음악, 속삭이듯 부르는 노래", 60, "숨소리 살린 가까운 소리 + 고음 공기감 + 울림 적게"),
            ("몽환 · 꿈결", "몽환적인 인디, 새벽 감성, 잔잔한 엔딩", 65, "겹친 목소리 + 긴 메아리 + 넓은 울림"),
        };

        public static float[] Vibe(float[] x, int i, double amount)
        {
            double k = Math.Max(0, Math.Min(1.5, amount / 100)), pk = Dsp.Db(Dsp.Peak(x)); var y = x;
            switch (i)
            {
                case 0: y = Dsp.Eq(y, 90, 3 * k, -1 * k, -2 * k, -1 * k); y = Saturate(y, 0.25 * k, 0.5 * Math.Min(1, k)); y = Breathy(y, 0.08 * k, 2500); y = Dsp.Compress(y, -18 - 6 * k, 2 + 2 * k); y = Dsp.Reverb(y, 0.45, 0.6, 0.14 * k); break;
                case 1: y = Dsp.Transpose(y, 0, 0.5 * k); y = Dsp.Eq(y, 120, -1 * k, -1.5 * k, 3 * k, 4 * k); y = Dsp.DeEss(y, 5); y = Dsp.Compress(y, -20, 3); y = Dsp.Delay(y, 380, 0.25, 0.1 * k); y = Dsp.Reverb(y, 0.8, 0.4, 0.26 * k); break;
                case 2: y = Dsp.Eq(y, 100, 0, 3.5 * k, 1.5 * k, 0); y = Vibrato(y, 5.8, 22 * k); y = Saturate(y, 0.15 * k, 0.4); y = Dsp.Compress(y, -20, 3); y = Dsp.Delay(y, 130, 0.2, 0.16 * k); y = Dsp.Reverb(y, 0.55, 0.5, 0.18 * k); break;
                case 3: y = Dsp.Eq(y, 100, 2 * k, -2 * k, -1 * k, 2.5 * k); y = Dsp.Compress(y, -22, 3.5); y = Dsp.Doubler(y, 0.25 * k); y = Dsp.Delay(y, 300, 0.2, 0.1 * k); y = Dsp.Reverb(y, 0.65, 0.5, 0.2 * k); break;
                case 4: y = Dsp.Eq(y, 130, -1 * k, 4 * k, 2 * k, -1 * k); y = Saturate(y, 0.7 * k, Math.Min(1, 0.75 * k + 0.1)); y = Dsp.Compress(y, -24, 2 + 3 * k); y = Dsp.Reverb(y, 0.35, 0.5, 0.1 * k); break;
                case 5:
                    {
                        var w = Run(y, Biquad.HighPass(320, 0.7), Biquad.HighPass(320, 0.7), Biquad.LowPass(3400, 0.7), Biquad.LowPass(3400, 0.7));
                        w = Saturate(w, 0.35, 0.6); w = Vibrato(w, 0.6, 10); w = Vinyl(w, 1); w = Dsp.Normalize(w, pk);
                        y = Dsp.Mix(y, Math.Max(0, 1 - k), w, Math.Min(1, k)); break;
                    }
                case 6: y = Dsp.Eq(y, 120, -2 * k, -1 * k, 2 * k, 3 * k); y = Breathy(y, 0.14 * k, 3000); y = Dsp.Compress(y, -26, 2 + 2 * k); y = Dsp.Reverb(y, 0.3, 0.6, 0.08 * k); break;
                default: y = Dsp.Eq(y, 150, -1 * k, -2 * k, -1 * k, 2 * k); y = Dsp.Doubler(y, 0.35 * k); y = Dsp.Delay(y, 420, 0.4, 0.2 * k); y = Dsp.Reverb(y, 0.92, 0.4, 0.35 * k); break;
            }
            if (y.Length != x.Length) Array.Resize(ref y, x.Length);
            return Dsp.Normalize(y, Math.Min(-1, pk));
        }

        /// <summary>앞뒤 조용한 곳 자르기(여유 pad초)</summary>
        public static float[] TrimSilence(float[] x, out int start, out int end, double pad = 0.15)
        {
            int F = x.Length / Hop; var r = new double[F]; double mx = 0;
            for (int f = 0; f < F; f++) { double s = 0; for (int i = f * Hop; i < (f + 1) * Hop; i++) s += x[i] * x[i]; r[f] = Math.Sqrt(s / Hop); mx = Math.Max(mx, r[f]); }
            start = 0; end = x.Length; if (F == 0) return (float[])x.Clone();
            var sorted = r.OrderBy(v => v).ToArray(); double noise = sorted[(int)(F * 0.1)], th = Math.Max(Math.Max(noise * 4, mx * 0.04), 1e-4);
            int a = 0, b = F - 1; while (a < F && r[a] < th) a++; while (b > a && r[b] < th) b--;
            if (a >= F) return (float[])x.Clone();
            start = Math.Max(0, a * Hop - (int)(pad * SR)); end = Math.Min(x.Length, (b + 1) * Hop + (int)(pad * SR));
            var y = new float[end - start]; Array.Copy(x, start, y, 0, y.Length);
            return Dsp.Fade(y, 0.01, 0.03);
        }

        /// <summary>숨소리 줄이기: 노래 사이(목소리 없는 곳)의 작은 바람 소리만 낮춤</summary>
        public static float[] BreathReduce(float[] x, double amountDb = 12)
        {
            var pt = Dsp.Yin(x); int F = pt.F0.Length;
            var vs = new List<double>(); for (int f = 0; f < F; f++) if (pt.F0[f] > 0) vs.Add(pt.Rms[f]);
            if (vs.Count == 0) return (float[])x.Clone();
            vs.Sort(); double rf = vs[vs.Count / 2] * Dsp.FromDb(-10); const int near = 6;
            var dist = new int[F]; int last = -1000000;
            for (int f = 0; f < F; f++) { if (pt.F0[f] > 0) last = f; dist[f] = f - last; }
            last = 1000000; for (int f = F - 1; f >= 0; f--) { if (pt.F0[f] > 0) last = f; dist[f] = Math.Min(dist[f], last - f); }
            var g = new double[F]; for (int f = 0; f < F; f++) g[f] = pt.F0[f] <= 0 && dist[f] > near && pt.Rms[f] < rf ? Dsp.FromDb(-amountDb) : 1;
            var y = new float[x.Length]; double cur = 1, sm = Math.Exp(-1 / (0.01 * SR));
            for (int i = 0; i < x.Length; i++) { double tg = g[Math.Min(F - 1, i / Hop)]; cur = sm * cur + (1 - sm) * tg; y[i] = (float)(x[i] * cur); }
            return y;
        }

        /// <summary>노래방 울림(박자 반 칸 메아리 + 울림)</summary>
        public static float[] Echo(float[] x, double ms) => Dsp.Reverb(Dsp.Delay(x, ms, 0.3, 0.18), 0.75, 0.5, 0.28);
    }

    /// <summary>AI 가이드 노래: 톱니파 성대 소리 → 모음 공명 3개 + 자음 잡음 흉내. 서버·키 없이 PC 안에서.</summary>
    static class Singer
    {
        const int SR = Dsp.SR;
        static readonly Dictionary<string, double[]> VowelF = new Dictionary<string, double[]>
        {
            ["a"] = new double[] { 750, 1300, 2600 }, ["e"] = new double[] { 500, 1850, 2600 }, ["eo"] = new double[] { 580, 1000, 2500 }, ["o"] = new double[] { 420, 800, 2500 },
            ["u"] = new double[] { 340, 850, 2300 }, ["eu"] = new double[] { 350, 1400, 2400 }, ["i"] = new double[] { 280, 2200, 3000 },
        };
        static readonly string[][] JungV =
        {
            new[] { "a" }, new[] { "e" }, new[] { "i", "a" }, new[] { "i", "e" }, new[] { "eo" }, new[] { "e" }, new[] { "i", "eo" }, new[] { "i", "e" }, new[] { "o" }, new[] { "o", "a" }, new[] { "o", "e" },
            new[] { "o", "e" }, new[] { "i", "o" }, new[] { "u" }, new[] { "u", "eo" }, new[] { "u", "e" }, new[] { "u", "i" }, new[] { "i", "u" }, new[] { "eu" }, new[] { "eu", "i" }, new[] { "i" },
        };
        // 첫소리: 종류(s 터짐, f 마찰, h ㅎ, n 콧소리, l ㄹ, 0 없음), 잡음 중심Hz, 길이ms
        static readonly (char T, double Hz, double Ms)[] ChoC =
        {
            ('s', 1800, 18), ('s', 1800, 12), ('n', 1500, 55), ('s', 4000, 18), ('s', 4000, 12), ('l', 1300, 28), ('n', 1000, 55), ('s', 1000, 18), ('s', 1000, 12), ('f', 5000, 85),
            ('f', 5000, 100), ('0', 0, 0), ('f', 3500, 45), ('f', 3500, 35), ('f', 3500, 70), ('s', 1800, 55), ('s', 4000, 55), ('s', 1000, 55), ('h', 0, 60),
        };
        static readonly string[] JongC = { "", "x", "x", "x", "n", "n", "n", "x", "l", "l", "l", "l", "l", "l", "l", "l", "n", "x", "x", "x", "x", "ng", "x", "x", "x", "x", "x", "x" };

        public static (int Cho, int Jung, int Jong) Hangul(string c)
        {
            int u = string.IsNullOrEmpty(c) ? -1 : c[0] - 0xAC00;
            if (u < 0 || u >= 11172) return (11, 0, 0); // 한글이 아니면 '아'
            return (u / 588, (u % 588) / 28, u % 28);
        }

        class Res { public double y1, y2, a, b, c; }
        static void SetR(Res r, double f, double bw) { double rr = Math.Exp(-Math.PI * bw / SR), th = 2 * Math.PI * Math.Min(f, SR * 0.45) / SR; r.b = 2 * rr * Math.Cos(th); r.c = -rr * rr; r.a = 1 - r.b - r.c; }
        static double RunR(Res r, double x) { double v = r.a * x + r.b * r.y1 + r.c * r.y2; r.y2 = r.y1; r.y1 = v; return v; }

        /// <summary>노래 전체 길이의 가이드 목소리</summary>
        public static float[] Sing(Song s, string voice = null)
        {
            double spb = s.SecPerBeat; int n = (int)((s.TotalBars * 4 + 2) * spb * SR); var y = new float[n];
            bool fem = (voice ?? s.Idea?.Voice) == "여자"; double fs = fem ? 1.17 : 1;
            uint seed = 7; Func<double> rnd = () => { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed / 2147483648.0 - 1; };
            var R = new[] { new Res(), new Res(), new Res() }; double[] BW = { 90, 110, 170 };
            double ph = 0, tilt = 0, prevMidi = 0;
            var notes = s.Melody.OrderBy(m => m.Beat).ToList();
            for (int k = 0; k < notes.Count; k++)
            {
                var nt = notes[k]; int st = (int)(nt.Beat * spb * SR); double dur = Math.Max(0.12, nt.Len * spb); int len = (int)(dur * SR);
                var h = Hangul(nt.Syl ?? "라"); var jv = JungV[h.Jung]; var cc = ChoC[h.Cho]; string coda = JongC[h.Jong];
                double[] vA = VowelF[jv[0]], vB = VowelF[jv[jv.Length - 1]];
                int consS = cc.T == '0' ? 0 : Math.Min((int)(cc.Ms / 1000 * SR), (int)(len * 0.3));
                int codaS = coda.Length > 0 ? (int)(len * (coda == "x" ? 0.12 : 0.28)) : 0;
                int glideS = jv.Length > 1 ? (int)(0.07 * SR) : 0;
                Biquad nbH = null, nbL = null; if (cc.T == 's' || cc.T == 'f') { nbH = Biquad.HighPass(Math.Max(500, cc.Hz * 0.6), 0.7); nbL = Biquad.LowPass(Math.Min(15000, cc.Hz * 1.8), 0.7); }
                double gap = k > 0 ? nt.Beat * spb - (notes[k - 1].Beat + notes[k - 1].Len) * spb : 9;
                double startMidi = prevMidi > 0 && gap < 0.25 ? prevMidi : nt.Midi; prevMidi = nt.Midi;
                for (int i = 0; i < len && st + i < n; i++)
                {
                    double t = (double)i / SR; int vi = i - consS;
                    if ((i & 31) == 0)
                    {
                        double[] F;
                        if (vi < 0) F = cc.T == 'n' ? new[] { 250, cc.Hz, 2500 } : cc.T == 'l' ? new double[] { 350, 1300, 2700 } : vA;
                        else if (glideS > 0 && vi < glideS) { double w = (double)vi / glideS; F = vA.Select((v, j) => v + (vB[j] - v) * w).ToArray(); }
                        else F = vB;
                        bool inCoda = codaS > 0 && i > len - codaS;
                        if (inCoda && coda != "x") F = coda == "l" ? new double[] { 350, 1250, 2700 } : coda == "ng" ? new double[] { 260, 1100, 2500 } : new double[] { 250, 1300, 2500 };
                        for (int j = 0; j < 3; j++) SetR(R[j], F[j] * fs, BW[j] * (j == 0 && (inCoda || (cc.T == 'n' && vi < 0)) ? 0.6 : 1));
                    }
                    double gl = Math.Min(1, t / 0.04), m = startMidi + (nt.Midi - startMidi) * gl + (t > 0.3 ? 0.28 * Math.Sin(2 * Math.PI * 5.4 * (t - 0.3)) * Math.Min(1, (t - 0.3) * 4) : 0);
                    double f0 = 440 * Math.Pow(2, (m - 69) / 12), dt = f0 / SR; ph += dt; if (ph >= 1) ph -= 1;
                    double saw = 2 * ph - 1; if (ph < dt) { double q = ph / dt; saw -= q + q - q * q - 1; } else if (ph > 1 - dt) { double q = (ph - 1) / dt; saw -= q * q + q + q + 1; }
                    tilt += 0.12 * (saw - tilt);
                    double env = Math.Min(1, t / 0.02) * Math.Min(1, (len - i) / (0.035 * SR));
                    if (vi < 0) env *= cc.T == 'n' ? 0.45 : cc.T == 'l' ? 0.6 : 0;
                    else if (consS > 0 && vi < 0.015 * SR) env *= vi / (0.015 * SR);
                    if (codaS > 0 && i > len - codaS) env *= coda == "x" ? 0 : 0.5;
                    double src = tilt * env + rnd() * 0.02 * env;
                    double v2 = RunR(R[2], RunR(R[1], RunR(R[0], src)));
                    if (vi < 0 && cc.T != 'n' && cc.T != 'l' && cc.T != '0')
                    {
                        double ce = Math.Min(1, i / (0.004 * SR)) * Math.Min(1, (consS - i) / (0.006 * SR));
                        if (cc.T == 'h') v2 += RunR(R[0], rnd() * 0.25) * ce;
                        else v2 += nbL.Run(nbH.Run((float)rnd())) * ce * (cc.T == 'f' ? 0.22 : 0.35);
                    }
                    y[st + i] += (float)(v2 * nt.Vel);
                }
            }
            return Dsp.Normalize(Dsp.Reverb(y, 0.35, 0.5, 0.1), -3);
        }

        public class Line { public string Text, Sec; public double T0, T1, T2; public List<double> Notes = new List<double>(); public List<Note> Ns = new List<Note>(); }
        /// <summary>노래방 가사 줄(초) — 멜로디에 실린 글자 순서대로 줄을 나눔</summary>
        public static List<Line> LyricLines(Song s)
        {
            double spb = s.SecPerBeat; var res = new List<Line>();
            foreach (var sec in s.Sections)
            {
                if (sec.Lines == null) continue;
                var mel = s.Melody.Where(m => m.Syl != null && m.Beat >= sec.StartBar * 4 && m.Beat < (sec.StartBar + sec.Bars) * 4).ToList(); int k = 0;
                foreach (var line in sec.Lines)
                {
                    int c = Composer.Syllables(line).Count; if (c == 0) continue;
                    var ns = mel.Skip(k).Take(c).ToList(); k += c; if (ns.Count == 0) continue;
                    var L = new Line { Text = line.Trim(), Sec = sec.Name, T0 = ns[0].Beat * spb, T1 = (ns[ns.Count - 1].Beat + ns[ns.Count - 1].Len) * spb };
                    L.Notes.AddRange(ns.Select(m => m.Beat * spb)); L.Ns.AddRange(ns); res.Add(L);
                }
            }
            for (int i = 0; i < res.Count; i++) res[i].T2 = i + 1 < res.Count ? res[i + 1].T0 : res[i].T1 + 2;
            return res;
        }
    }
}
