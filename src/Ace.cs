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
    /// v0.4.0: AI 가수 가이드 — ACE-Step 1.5(MIT, 이 PC 그래픽카드, 언어 모델 0.6B)가 가사를 실제 노래로 부름.
    /// 작곡 탭의 빠르기·조·박자·장르·분위기를 그대로 주고, 노래 길이는 가사 길이에 맞춰 자동으로 늘림.
    /// 멜로디는 AI 가수가 새로 지어 부르므로 작곡한 음과 똑같지는 않음(같은 가사·빠르기·조).
    /// 서버·키·돈 없음. 모델이 없으면 사람 목소리(Qwen)나 기계 목소리로.
    /// </summary>
    static class AceSinger
    {
        const int SR = Wav.SR;
        public const string Lm = "acestep-5Hz-lm-0.6B";

        public static string Home
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("DANDI_ACE_HOME"); if (!string.IsNullOrEmpty(env)) return env;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "클로드", "노래모델", "ACE-Step-1.5");
            }
        }
        public static string Python => Path.Combine(Home, ".venv", "Scripts", "python.exe");
        public static bool Available
        {
            get
            {
                try
                {
                    var ck = Path.Combine(Home, "checkpoints");
                    return File.Exists(Python) && Directory.Exists(Path.Combine(ck, "acestep-v15-turbo")) && Directory.Exists(Path.Combine(ck, Lm));
                }
                catch { return false; }
            }
        }
        static string Dir { get { var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DandiSong", "ace"); Directory.CreateDirectory(d); return d; } }

        static string Script()
        {
            var p = Path.Combine(Dir, "sing_ace.py");
            using (var st = typeof(AceSinger).Assembly.GetManifestResourceStream("sing_ace.py"))
            using (var ms = new MemoryStream()) { st.CopyTo(ms); var b = ms.ToArray(); if (!File.Exists(p) || !File.ReadAllBytes(p).SequenceEqual(b)) File.WriteAllBytes(p, b); }
            return p;
        }

        // ───── 작곡 정보 → AI 가수에게 줄 글 ─────
        static readonly Dictionary<string, string> GenreEn = new Dictionary<string, string>
        {
            ["발라드"] = "Korean ballad", ["댄스팝"] = "K-pop", ["트로트"] = "Korean trot",
            ["힙합"] = "melodic Korean hip hop", ["록"] = "Korean rock", ["어쿠스틱"] = "acoustic folk pop",
            ["시티팝"] = "Korean city pop", ["R&B"] = "Korean R&B, smooth",
        };
        static readonly Dictionary<string, string> MoodEn = new Dictionary<string, string>
        {
            ["밝음"] = "bright, cheerful", ["설렘"] = "sweet, fluttering", ["잔잔"] = "calm, warm", ["슬픔"] = "sad, emotional",
            ["신남"] = "energetic, upbeat", ["웅장"] = "epic, powerful",
        };
        static readonly string[] KeyEn = { "C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" };

        public static string Caption(Song s, bool female)
        {
            string g = s.Genre != null && GenreEn.TryGetValue(s.Genre, out var ge) ? ge : "Korean pop";
            string m = s.Mood != null && MoodEn.TryGetValue(s.Mood, out var me) ? me : "warm";
            // 12-16 시험: 'a cappella'로 주면 앞 간주 없이 바로 노래가 시작되고 가사 8줄이 모두 또렷(반주 넣으면 6줄). 후렴에서 반주가 조금 붙을 수 있음
            return $"a cappella, solo {(female ? "female" : "male")} vocal only, no instruments, {g}, {m}, clear Korean pronunciation, lead vocal upfront";
        }

        public static string KeyText(Song s) => KeyEn[((s.Key % 12) + 12) % 12] + (s.Minor ? " minor" : " major");

        /// <summary>섹션 이름 → [verse]/[chorus]/[bridge] 표시를 붙인 가사</summary>
        public static string LyricsText(Song s, out int lines, out int syl)
        {
            var sb = new StringBuilder(); lines = 0; syl = 0;
            foreach (var sec in s.Sections)
            {
                if (sec.Lines == null) continue;
                var ls = sec.Lines.Select(l => l.Trim()).Where(l => Composer.Syllables(l).Count > 0).ToList(); if (ls.Count == 0) continue;
                string n = sec.Name ?? "";
                string tag = n.Contains("후렴") ? "[chorus]" : n.Contains("브릿지") ? "[bridge]" : n.Contains("프리") ? "[pre-chorus]" : "[verse]";
                if (sb.Length > 0) sb.Append("\n");
                sb.Append(tag).Append("\n");
                foreach (var l in ls) { sb.Append(l).Append("\n"); lines++; syl += Composer.Syllables(l).Count; }
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// 가사 길이에 맞춘 노래 길이(초). 12-16 시험: 8줄·80BPM·45초면 마지막 줄이 잘림(앞 간주 약 10~18초).
        /// 'a cappella'로 주면 앞 간주가 거의 없고 8줄을 49초에 다 부름(80BPM).
        /// → 줄당 6초·글자당 0.5초(80BPM 기준, 느리면 길게·빠르면 짧게) 중 긴 것 + 여유 8초. 끝의 조용한 부분은 잘라 냄.
        /// (작곡 길이는 쓰지 않음: 작곡에는 전주·간주가 들어 있어 64BPM 8줄이 100초로 잡혀 너무 길었음)
        /// </summary>
        public static int Duration(Song s, int lines, int syl)
        {
            double tempo = Math.Max(0.6, Math.Min(1.5, 80.0 / Math.Max(40, s.Bpm)));
            double need = Math.Max(lines * 6.0, syl * 0.5) * tempo + 8;
            return (int)Math.Max(20, Math.Min(300, Math.Ceiling(need)));
        }

        static string Key(string a)
        {
            using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(a))).Replace("-", "").Substring(0, 20).ToLowerInvariant();
        }

        /// <summary>AI 가수가 노래 전체를 부름(앱 샘플레이트·모노). 같은 가사·설정이면 저장해 둔 것을 바로 씀. 실패하면 예외</summary>
        public static float[] Sing(Song s, bool female, Action<string> prog, out string summary)
        {
            string lyrics = LyricsText(s, out int lines, out int syl);
            if (lines == 0) throw new Exception("가사가 없어요. [작사] 탭에서 가사를 만들고 작곡할 때 '작사 탭 가사 쓰기'를 켜 주세요.");
            int dur = Duration(s, lines, syl); string cap = Caption(s, female), key = KeyText(s);
            int seed = 42 + (s.Idea?.Seed ?? 1);
            string k = Key(string.Join("|", lyrics, cap, key, s.Bpm, dur, seed, Lm));
            string wav = Path.Combine(Dir, k + ".wav"), meta = Path.Combine(Dir, k + ".json");
            var js = new JavaScriptSerializer();
            Dictionary<string, object> r;
            if (File.Exists(wav) && File.Exists(meta)) { r = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(meta, Encoding.UTF8)); r["cached"] = true; }
            else
            {
                r = RunPy(new Dictionary<string, object>
                {
                    ["lyrics"] = lyrics, ["caption"] = cap, ["bpm"] = s.Bpm, ["key"] = key, ["timesig"] = "4",
                    ["duration"] = dur, ["seed"] = seed, ["lm"] = Lm, ["lang"] = "ko", ["out"] = wav,
                }, prog, dur);
                File.WriteAllText(meta, js.Serialize(r), Encoding.UTF8);
            }
            var y = TrimTail(Wav.Read(wav));
            string took = r.ContainsKey("cached") ? "저장해 둔 것" : (r.TryGetValue("total_sec", out var ts) ? $"{Convert.ToDouble(ts):0}초 걸림" : "");
            summary = $"AI 가수({(female ? "여자" : "남자")}, 0.6B) 가사 {lines}줄 · 노래 {dur}초 · {took}";
            return y;
        }

        /// <summary>끝의 조용한 부분(-40dB 아래)을 1초만 남기고 자름</summary>
        static float[] TrimTail(float[] y)
        {
            int last = y.Length - 1; while (last > 0 && Math.Abs(y[last]) < 0.01f) last--;
            int n = Math.Min(y.Length, last + SR); if (n >= y.Length || n < SR * 5) return y;
            var z = new float[n]; Array.Copy(y, z, n);
            for (int i = 0; i < SR / 2 && i < n; i++) z[n - 1 - i] *= i / (float)(SR / 2);
            return z;
        }

        static Dictionary<string, object> RunPy(Dictionary<string, object> job, Action<string> prog, int dur)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var jp = Path.Combine(Dir, "job_" + DateTime.Now.Ticks + ".json"); File.WriteAllText(jp, js.Serialize(job), new UTF8Encoding(false));
            var outp = jp + ".out.json"; if (File.Exists(outp)) File.Delete(outp);
            var psi = new ProcessStartInfo(Python, "\"" + Script() + "\" \"" + jp + "\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Home, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8"; psi.EnvironmentVariables["DANDI_ACE_HOME"] = Home;
            psi.EnvironmentVariables["HF_HUB_OFFLINE"] = "1"; psi.EnvironmentVariables["TRANSFORMERS_OFFLINE"] = "1";
            var errTail = new StringBuilder(); var sw = Stopwatch.StartNew(); string stage = "준비 중";
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return; var l = e.Data.Trim();
                    if (l.StartsWith("load ")) stage = l.Substring(5);
                    else if (l.StartsWith("step ")) stage = l.Substring(5);
                    else if (l.StartsWith("wait ")) stage = "⏳ " + l.Substring(5);
                    else return;
                    prog?.Invoke($"AI 가수: {stage} · {sw.Elapsed.TotalSeconds:0}초");
                };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) { errTail.AppendLine(e.Data); if (errTail.Length > 4000) errTail.Remove(0, errTail.Length - 3000); } };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                // 진행 시간도 몇 초마다 보여 줌(모델 불러오기·노래 부르기 사이에 줄이 한동안 안 나옴)
                int limitMs = (8 + dur / 10) * 60000;
                while (!p.WaitForExit(3000))
                {
                    prog?.Invoke($"AI 가수: {stage} · {sw.Elapsed.TotalSeconds:0}초 (보통 1~2분)");
                    if (sw.ElapsedMilliseconds > limitMs) { try { p.Kill(); } catch { } throw new Exception("AI 가수가 너무 오래 걸려 멈췄어요"); }
                }
                p.WaitForExit();
            }
            try { File.Delete(jp); } catch { }
            if (!File.Exists(outp)) { var t = errTail.ToString().Trim(); throw new Exception("AI 가수 노래 만들기 실패" + (t.Length > 0 ? ": " + t.Split('\n').Last().Trim() : "")); }
            var r = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(outp, Encoding.UTF8)); try { File.Delete(outp); } catch { }
            if (r.TryGetValue("error", out var er)) throw new Exception(er.ToString());
            return r;
        }
    }
}
