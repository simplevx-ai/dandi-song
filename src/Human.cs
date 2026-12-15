using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Dandi
{
    /// <summary>
    /// v0.3.0: 사람 같은 AI 가이드 — Qwen3-TTS(이 PC 그래픽카드, 이미 받아 둔 모델)로 가사를 사람 목소리로 읽게 한 뒤,
    /// 글자(음절)마다 멜로디 음 높이·길이에 맞춰 음정 바꾸기·늘이기(TD-PSOLA). 서버·키·돈 없음. 모델이 없으면 기계 목소리로.
    /// </summary>
    static class HumanSinger
    {
        const int SR = Wav.SR, Hop = PitchTrack.Hop;
        public const string Instruct = "노래 가사를 천천히, 또박또박, 부드럽게 노래하듯 읽어 주세요";

        public static string QwenHome
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("DANDI_QWEN_HOME"); if (!string.IsNullOrEmpty(env)) return env;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "클로드", "쇼츠메이커");
            }
        }
        public static string Python => Path.Combine(QwenHome, "qwen_env", "Scripts", "python.exe");
        public static bool Available
        {
            get
            {
                try { return File.Exists(Python) && Directory.Exists(Path.Combine(QwenHome, "qwen_models", "hub", "models--Qwen--Qwen3-TTS-12Hz-1.7B-CustomVoice")); }
                catch { return false; }
            }
        }
        static string Dir { get { var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DandiSong", "tts"); Directory.CreateDirectory(d); return d; } }

        static string Script()
        {
            var p = Path.Combine(Dir, "sing_tts.py");
            using (var st = typeof(HumanSinger).Assembly.GetManifestResourceStream("sing_tts.py"))
            using (var ms = new MemoryStream()) { st.CopyTo(ms); var b = ms.ToArray(); if (!File.Exists(p) || !File.ReadAllBytes(p).SequenceEqual(b)) File.WriteAllBytes(p, b); }
            return p;
        }

        /// <summary>파이썬(qwen_env)으로 sing_tts.py를 돌림. 진행 줄은 prog로</summary>
        static Dictionary<string, object> RunPy(Dictionary<string, object> job, Action<string> prog, int timeoutMin = 20)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var jp = Path.Combine(Dir, "job_" + DateTime.Now.Ticks + ".json"); File.WriteAllText(jp, js.Serialize(job), new UTF8Encoding(false));
            var outp = jp + ".out.json"; if (File.Exists(outp)) File.Delete(outp);
            var psi = new ProcessStartInfo(Python, "\"" + Script() + "\" \"" + jp + "\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8"; psi.EnvironmentVariables["DANDI_QWEN_HOME"] = QwenHome;
            var errTail = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return; var l = e.Data.Trim();
                    if (l.StartsWith("prog ")) { var a = l.Split(' '); prog?.Invoke($"AI 목소리 만드는 중… {a[1]}/{a[2]}줄"); }
                    else if (l.StartsWith("load ")) prog?.Invoke("AI 목소리 모델 불러오는 중… (처음엔 30초쯤)");
                    else if (l.StartsWith("wait ")) prog?.Invoke("⏳ " + l.Substring(5));
                };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) { errTail.AppendLine(e.Data); if (errTail.Length > 4000) errTail.Remove(0, errTail.Length - 3000); } };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMin * 60000)) { try { p.Kill(); } catch { } throw new Exception("AI 목소리 만들기가 너무 오래 걸려 멈췄어요"); }
                p.WaitForExit();
            }
            try { File.Delete(jp); } catch { }
            if (!File.Exists(outp)) { var t = errTail.ToString().Trim(); throw new Exception("AI 목소리 만들기 실패" + (t.Length > 0 ? ": " + t.Split('\n').Last().Trim() : "")); }
            var r = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(outp, Encoding.UTF8)); try { File.Delete(outp); } catch { }
            if (r.TryGetValue("error", out var er)) throw new Exception(er.ToString());
            return r;
        }

        static string Key(string speaker, string text)
        {
            using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(speaker + "|" + Instruct + "|" + text))).Replace("-", "").Substring(0, 20).ToLowerInvariant();
        }

        public class Spoken { public float[] X; public List<(double s, double e, string w)> Words = new List<(double, double, string)>(); public string Heard; }

        /// <summary>가사 줄마다 사람 목소리(읽기) — 한 번 만든 줄은 저장해 두고 다시 씀</summary>
        public static Dictionary<string, Spoken> Speak(IEnumerable<string> lines, string speaker, Action<string> prog)
        {
            var js = new JavaScriptSerializer(); var res = new Dictionary<string, Spoken>(); var todo = new List<object>();
            foreach (var t in lines.Distinct())
            {
                string k = Key(speaker, t), wav = Path.Combine(Dir, k + ".wav"), meta = Path.Combine(Dir, k + ".json");
                if (!(File.Exists(wav) && File.Exists(meta))) todo.Add(new Dictionary<string, object> { ["text"] = t, ["out"] = wav });
            }
            if (todo.Count > 0)
            {
                var r = RunPy(new Dictionary<string, object> { ["mode"] = "tts", ["speaker"] = speaker, ["instruct"] = Instruct, ["items"] = todo }, prog);
                foreach (Dictionary<string, object> it in (System.Collections.ArrayList)r["items"])
                    File.WriteAllText(Path.ChangeExtension(it["out"].ToString(), ".json"), js.Serialize(it), Encoding.UTF8);
            }
            foreach (var t in lines.Distinct())
            {
                string k = Key(speaker, t), wav = Path.Combine(Dir, k + ".wav"), meta = Path.Combine(Dir, k + ".json");
                if (!File.Exists(wav)) continue;
                var m = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(meta, Encoding.UTF8)); var sp = new Spoken { X = Wav.Read(wav), Heard = m.TryGetValue("heard", out var h) ? h?.ToString() : "" };
                if (m.TryGetValue("words", out var ws) && ws is System.Collections.ArrayList al)
                    foreach (System.Collections.ArrayList w in al) sp.Words.Add((Convert.ToDouble(w[0]), Convert.ToDouble(w[1]), w[2].ToString()));
                res[t] = sp;
            }
            return res;
        }

        /// <summary>받아쓰기(faster-whisper)로 소리 파일이 어떻게 들리는지</summary>
        public static List<string> Transcribe(IEnumerable<string> files, Action<string> prog = null)
        {
            var r = RunPy(new Dictionary<string, object> { ["mode"] = "asr", ["files"] = files.ToList() }, prog);
            return ((System.Collections.ArrayList)r["items"]).Cast<Dictionary<string, object>>().Select(d => d["text"].ToString()).ToList();
        }

        // ───────────── 읽은 목소리 → 노래 ─────────────
        static bool IsSyl(char c) => (c >= 0xAC00 && c <= 0xD7A3) || char.IsLetterOrDigit(c);

        /// <summary>
        /// 읽은 소리에서 글자(음절)마다 시작 위치 찾기.
        /// ① 말소리 덩어리(쉼 120ms 이상으로 나뉨) ② 받아쓰기 단어 시각으로 글자마다 대략 위치 → 덩어리에 나눠 담기
        /// ③ 덩어리 안에서 모음 소리 봉우리(글자마다 하나)를 찾고, 봉우리 사이 가장 조용한 곳을 경계로
        /// </summary>
        public static int[] Syllabify(float[] x, List<(double s, double e, string w)> words, int n) => Syllabify(x, words, n, out _);
        public static int[] Syllabify(float[] x, List<(double s, double e, string w)> words, int n, out int[] ends)
        {
            // 300~3000Hz 소리 크기(모음이 큰 곳)
            var bp = (float[])x.Clone(); foreach (var f in new[] { Biquad.HighPass(300, 0.7), Biquad.LowPass(3000, 0.7) }) for (int i = 0; i < bp.Length; i++) bp[i] = f.Run(bp[i]);
            int F = Math.Max(1, x.Length / Hop); var r = new double[F];
            for (int f = 0; f < F; f++) { double s = 0; int a = f * Hop, b = Math.Min(x.Length, a + Hop); for (int i = a; i < b; i++) s += bp[i] * bp[i]; r[f] = Math.Sqrt(s / Math.Max(1, b - a)); }
            var sm = new double[F]; for (int f = 0; f < F; f++) { double s = 0; int c = 0; for (int k = -2; k <= 2; k++) if (f + k >= 0 && f + k < F) { s += r[f + k]; c++; } sm[f] = s / c; }
            double mx = Math.Max(1e-6, sm.Max()), th = mx * 0.08;
            // ① 덩어리
            var chunks = new List<(int a, int b)>(); int st = -1, quiet = 0;
            for (int f = 0; f < F; f++)
            {
                if (sm[f] >= th) { if (st < 0) st = f; quiet = 0; }
                else if (st >= 0 && ++quiet >= 12) { chunks.Add((st, f - quiet + 1)); st = -1; quiet = 0; }
            }
            if (st >= 0) chunks.Add((st, F - quiet));
            chunks = chunks.Where(c => c.b - c.a >= 4).ToList();
            if (chunks.Count == 0) chunks.Add((0, F));
            int f0 = chunks[0].a, f1 = chunks[chunks.Count - 1].b;
            // ② 글자마다 대략 시각(받아쓰기 단어의 글자 비율)
            var pts = new List<(double fr, double t)>(); int tot = words.Sum(w => w.w.Count(IsSyl));
            if (tot > 0) { int pos = 0; foreach (var w in words) { int c = w.w.Count(IsSyl); if (c == 0) continue; pts.Add((pos / (double)tot, w.s)); pos += c; pts.Add((pos / (double)tot, w.e)); } }
            if (pts.Count < 2) pts = new List<(double, double)> { (0, f0 * Hop / (double)SR), (1, f1 * Hop / (double)SR) };
            double At(double fr) { for (int i = 1; i < pts.Count; i++) if (fr <= pts[i].fr) { var (a, ta) = pts[i - 1]; var (b, tb) = pts[i]; return b <= a ? tb : ta + (tb - ta) * (fr - a) / (b - a); } return pts[pts.Count - 1].t; }
            var cnt = new int[chunks.Count];
            for (int k = 0; k < n; k++)
            {
                double t = At((k + 0.5) / n) * SR / Hop; int best = 0; double bd0 = double.MaxValue;
                for (int c = 0; c < chunks.Count; c++) { double d = t < chunks[c].a ? chunks[c].a - t : t > chunks[c].b ? t - chunks[c].b : 0; if (d < bd0) { bd0 = d; best = c; } }
                cnt[best]++;
            }
            // 글자가 하나도 없는 덩어리는 버리지 않고(숨소리일 수 있음) 건너뜀. 글자 수가 덩어리 길이에 비해 너무 많으면 옆으로 옮김
            for (int pass = 0; pass < 3; pass++)
                for (int c = 0; c < chunks.Count; c++)
                {
                    int len = chunks[c].b - chunks[c].a, cap = Math.Max(1, len / 7);
                    while (cnt[c] > cap)
                    {
                        int nb = c + 1 < chunks.Count && (c == 0 || (chunks[c + 1].b - chunks[c + 1].a) / (double)(cnt[c + 1] + 1) > (chunks[c - 1].b - chunks[c - 1].a) / (double)(cnt[c - 1] + 1)) ? c + 1 : c - 1;
                        if (nb < 0 || nb >= chunks.Count) break; cnt[c]--; cnt[nb]++;
                    }
                }
            // ③ 덩어리 안에서 봉우리 → 경계
            var bound = new List<int>(); var chunkEnd = new List<int>();
            for (int c = 0; c < chunks.Count; c++)
            {
                int m = cnt[c]; if (m == 0) continue; int a0 = chunks[c].a, b0 = chunks[c].b;
                // 글자 수만큼 고르게 나눈 뒤, 경계를 가까운 조용한 곳(모음 사이 골짜기)으로 옮김
                bound.Add(a0); chunkEnd.Add(-1);
                double seg = (b0 - a0) / (double)m; int w = (int)Math.Max(1, seg * 0.35);
                for (int i = 1; i < m; i++)
                {
                    int c0 = (int)Math.Round(a0 + seg * i), bm = c0; double bv = double.MaxValue;
                    for (int f = Math.Max(bound[bound.Count - 1] + 3, c0 - w); f <= Math.Min(b0 - 3 * (m - i), c0 + w); f++)
                    { double v = sm[f] * (1 + 0.6 * Math.Abs(f - c0) / (double)w); if (v < bv) { bv = v; bm = f; } }
                    bound.Add(Math.Max(bound[bound.Count - 1] + 3, bm)); chunkEnd.Add(-1);
                }
                chunkEnd[chunkEnd.Count - 1] = b0 + 3; // 덩어리 마지막 글자는 쉼 앞에서 끝남
            }
            bound.Add(f1); chunkEnd.Add(-1);
            while (bound.Count < n + 1) { bound.Insert(bound.Count - 1, (bound[bound.Count - 2] + bound[bound.Count - 1]) / 2); chunkEnd.Insert(chunkEnd.Count - 1, -1); }
            for (int i = 1; i < bound.Count; i++) if (bound[i] <= bound[i - 1]) bound[i] = bound[i - 1] + 1;
            var res = bound.Take(n).Concat(new[] { bound[bound.Count - 1] }).Select(f => Math.Min(x.Length, f * Hop)).ToArray();
            ends = new int[n];
            for (int k = 0; k < n; k++) { int e = res[k + 1]; if (k < chunkEnd.Count && chunkEnd[k] > 0) e = Math.Min(e, chunkEnd[k] * Hop); ends[k] = Math.Max(res[k] + Hop * 3, Math.Min(x.Length, e)); }
            return res;
        }

        /// <summary>
        /// 한 줄을 노래로: 글자 k는 음 k의 시작 시각에 소리 나고, 첫 자음(약 60ms)은 그대로, 모음은 음 길이만큼 늘이고 음 높이는 멜로디로.
        /// notes: (줄 시작부터 초, 길이 초, midi)
        /// </summary>
        public static float[] RenderLine(float[] x, int[] bd, int[] ends, IList<(double t, double d, double midi)> notes, out int lead)
        {
            int n = Math.Min(bd.Length - 1, notes.Count); lead = 0;
            var pt = Dsp.Yin(x, 70, 700);
            // 말할 때 높낮이는 지우고, 옥타브 오류는 줄 가운데 값 기준으로 고침
            var vf = pt.F0.Where(v => v > 0).OrderBy(v => v).ToList(); double med = vf.Count > 0 ? vf[vf.Count / 2] : 200;
            var src = new double[pt.Frames];
            for (int f = 0; f < pt.Frames; f++)
            {
                var w = new List<double>(); for (int k = -4; k <= 4; k++) { int q = f + k; if (q < 0 || q >= pt.Frames || pt.F0[q] <= 0) continue; double v = pt.F0[q]; if (v > med * 1.7) v /= 2; else if (v < med * 0.6) v *= 2; w.Add(v); }
                if (w.Count > 0) { w.Sort(); src[f] = w[w.Count / 2]; } else src[f] = med;
            }
            int[] O = new int[n], D = new int[n];
            for (int k = 0; k < n; k++) { O[k] = (int)(notes[k].t * SR); D[k] = (int)(Math.Max(0.12, notes[k].d * 0.95) * SR); if (k + 1 < n) D[k] = Math.Min(D[k], (int)(notes[k + 1].t * SR) - O[k] - 1); D[k] = Math.Max(D[k], SR / 20); }
            int outLen = O[n - 1] + D[n - 1] + SR / 4;
            var oP = new List<double>(); var iP = new List<double>(); var cons = new int[n];
            void P(double o, double i) { if (oP.Count > 0 && o <= oP[oP.Count - 1]) o = oP[oP.Count - 1] + 1; if (iP.Count > 0 && i < iP[iP.Count - 1]) i = iP[iP.Count - 1]; oP.Add(o); iP.Add(i); }
            for (int k = 0; k < n; k++)
            {
                int L = Math.Max(1, ends[k] - bd[k]); int c = (int)Math.Min(Math.Min(0.06 * SR, 0.3 * L), 0.5 * D[k]); cons[k] = c;
                P(O[k], bd[k]); P(O[k] + c, bd[k] + c); P(O[k] + 0.85 * D[k], bd[k] + c + 0.8 * (L - c)); P(O[k] + D[k], ends[k] - 1);
            }
            var map = new TimeMap(oP.ToArray(), iP.ToArray());
            double Ratio(double c)
            {
                int k = 0; while (k + 1 < n && c >= bd[k + 1]) k++;
                int L = Math.Max(1, ends[k] - bd[k]); double m = notes[k].midi;
                bool legato = k > 0 && notes[k].t - (notes[k - 1].t + notes[k - 1].d) < 0.06;
                if (legato) { double w = Math.Min(1, (c - bd[k]) / (0.05 * SR)); m = notes[k - 1].midi + (m - notes[k - 1].midi) * Math.Max(0, w); }
                double tOut = c < bd[k] + cons[k] ? (c - bd[k]) / SR : (cons[k] + (c - bd[k] - cons[k]) / Math.Max(1.0, L - cons[k]) * (D[k] - cons[k])) / SR;
                if (tOut > 0.3) m += 0.25 * Math.Sin(2 * Math.PI * 5.5 * (tOut - 0.3)) * Math.Min(1, (tOut - 0.3) * 4);
                int f = Math.Max(0, Math.Min(pt.Frames - 1, (int)(c / Hop)));
                return Dsp.Hz(m) / Math.Max(60, src[f]);
            }
            // 읽은 목소리의 모음이 '목소리 없음'으로 잘못 잡히면 그 자리가 200Hz 고정음이 되므로, 큰 소리이고 옆에 목소리가 있으면 목소리로 채움
            double rmx = pt.Rms.Max(); var pt2 = new PitchTrack { F0 = (double[])pt.F0.Clone(), Rms = pt.Rms };
            for (int f = 0; f < pt.Frames; f++)
            {
                if (pt2.F0[f] > 0 || pt.Rms[f] < rmx * 0.06) continue;
                bool near = false; for (int k = -10; k <= 10 && !near; k++) { int q = f + k; if (q >= 0 && q < pt.Frames && pt.F0[q] > 0) near = true; }
                if (near) pt2.F0[f] = src[f];
            }
            var y = Dsp.Psola(x, pt2, Ratio, 1.0, map, outLen);
            // 음 사이 쉬는 곳은 조용히, 끝은 부드럽게
            var g = new float[outLen];
            for (int k = 0; k < n; k++)
            {
                int a = O[k], b = O[k] + D[k], fi = SR / 125, fo = (int)(0.03 * SR);
                for (int i = Math.Max(0, a); i < Math.Min(outLen, b + fo); i++)
                {
                    double v = i < a + fi ? (i - a) / (double)fi : i > b ? 1 - (i - b) / (double)fo : 1;
                    g[i] = (float)Math.Max(g[i], Math.Max(0, v));
                }
            }
            for (int i = 0; i < outLen; i++) y[i] *= g[i];
            return y;
        }

        /// <summary>노래 전체 가이드(사람 목소리). 실패하면 예외</summary>
        public static float[] Sing(Song s, bool female, Action<string> prog, out string summary)
        {
            var lines = Singer.LyricLines(s).Where(l => l.Ns.Count > 0).ToList();
            if (lines.Count == 0) throw new Exception("멜로디에 실린 가사가 없어요. 작곡할 때 '작사 탭 가사 쓰기'를 켜 주세요.");
            string speaker = female ? "Sohee" : "Dylan";
            var spoken = Speak(lines.Select(l => l.Text), speaker, prog);
            prog?.Invoke("멜로디에 맞춰 음정·길이 맞추는 중…");
            double spb = s.SecPerBeat; int total = (int)((s.TotalBars * 4 + 2) * spb * SR); var y = new float[total];
            bool songFemale = (s.Idea?.Voice ?? "남자") == "여자"; int oct = female && !songFemale ? 12 : !female && songFemale ? -12 : 0;
            int done = 0;
            foreach (var L in lines)
            {
                if (!spoken.TryGetValue(L.Text, out var sp) || sp.X.Length < SR / 10) continue;
                int n = L.Ns.Count; var bd = Syllabify(sp.X, sp.Words, n, out var ends);
                double t0 = L.Ns[0].Beat * spb;
                var notes = L.Ns.Select(m => (m.Beat * spb - t0, m.Len * spb, (double)m.Midi + oct)).ToList();
                var seg = RenderLine(sp.X, bd, ends, notes, out _);
                int st = (int)(t0 * SR); for (int i = 0; i < seg.Length && st + i < total; i++) y[st + i] += seg[i];
                done++;
            }
            summary = $"사람 목소리({(female ? "여자" : "남자")}) 가사 {done}/{lines.Count}줄";
            y = Dsp.Eq(y, 90, 0, 0, 1, 2);
            return Dsp.Normalize(Dsp.Reverb(y, 0.4, 0.5, 0.12), -3);
        }
    }
}
