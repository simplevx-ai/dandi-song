using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Dandi
{
    /// <summary>클로드 점검(v0.3.0): 내 가사·작곡·녹음을 숫자로 뽑아 클로드에게 현업 눈으로 점검받기</summary>
    static class SongReview
    {
        const int SR = Dsp.SR;

        public class Item { public string Text, Go; public override string ToString() => Text + (Go != null ? "   → " + GoName(Go) : ""); }
        public class Result
        {
            public List<(string Name, int Score)> Scores = new List<(string, int)>();
            public List<Item> Top = new List<Item>();
            public List<(string Title, List<Item> Items)> Parts = new List<(string, List<Item>)>();
            public string OneLine = "", Raw = "";
        }

        public static readonly string[] ScoreNames = { "요즘흐름", "가사", "작곡편곡", "녹음믹스", "완성도" };

        public static string GoName(string go)
        {
            if (go == null) return "";
            if (go.StartsWith("작사:")) return "작사 " + go.Substring(3) + "번째 줄";
            if (go == "작곡") return "작곡 탭";
            if (go.StartsWith("편집:")) return "편집 · " + go.Substring(3);
            return go;
        }

        // ───────── 크기(LUFS) — BS.1770 방식(K 거르개 + 400ms 묶음 + 두 번 거르기), 모노 기준 ─────────
        public static double Lufs(float[] x)
        {
            if (x == null || x.Length < SR / 2) return -70;
            var y = new double[x.Length];
            // 고음 선반(+4dB, 1500Hz) 다음 저음 자르기(38Hz)
            {
                double A = Math.Pow(10, 4.0 / 40), w = 2 * Math.PI * 1500 / SR, c = Math.Cos(w), al = Math.Sin(w) / (2 / Math.Sqrt(2)), sA = Math.Sqrt(A);
                double b0 = A * ((A + 1) + (A - 1) * c + 2 * sA * al), b1 = -2 * A * ((A - 1) + (A + 1) * c), b2 = A * ((A + 1) + (A - 1) * c - 2 * sA * al);
                double a0 = (A + 1) - (A - 1) * c + 2 * sA * al, a1 = 2 * ((A - 1) - (A + 1) * c), a2 = (A + 1) - (A - 1) * c - 2 * sA * al;
                Biquad(x.Select(v => (double)v).ToArray(), y, b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            }
            {
                double w = 2 * Math.PI * 38 / SR, c = Math.Cos(w), al = Math.Sin(w) / (2 * 0.5);
                double a0 = 1 + al; var z = (double[])y.Clone();
                Biquad(z, y, (1 + c) / 2 / a0, -(1 + c) / a0, (1 + c) / 2 / a0, -2 * c / a0, (1 - al) / a0);
            }
            int blk = (int)(0.4 * SR), step = (int)(0.1 * SR); var ms = new List<double>();
            for (int s = 0; s + blk <= y.Length; s += step) { double a = 0; for (int i = s; i < s + blk; i++) a += y[i] * y[i]; ms.Add(a / blk); }
            Func<double, double> L = m => -0.691 + 10 * Math.Log10(Math.Max(m, 1e-12));
            var g1 = ms.Where(m => L(m) > -70).ToList(); if (g1.Count == 0) return -70;
            double rel = L(g1.Average()) - 10; var g2 = g1.Where(m => L(m) > rel).ToList();
            return L((g2.Count > 0 ? g2 : g1).Average());
        }
        static void Biquad(double[] x, double[] y, double b0, double b1, double b2, double a1, double a2)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < x.Length; i++) { double v = b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2; x2 = x1; x1 = x[i]; y2 = y1; y1 = v; y[i] = v; }
        }

        // ───────── 가사 줄 (구간 이름·빈 줄 빼고 번호) ─────────
        public static List<string> LyricLines(string lyrics) =>
            (lyrics ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !(l.StartsWith("[") && l.EndsWith("]"))).ToList();

        static int Hangul(string s) => s.Count(ch => ch >= 0xAC00 && ch <= 0xD7A3);
        static char LastHangul(string s) { for (int i = s.Length - 1; i >= 0; i--) if (s[i] >= 0xAC00 && s[i] <= 0xD7A3) return s[i]; return ' '; }
        static int Vowel(char ch) => ch >= 0xAC00 && ch <= 0xD7A3 ? (ch - 0xAC00) / 28 % 21 : -1;
        static string Mid(double m) => Dsp.NoteShort[((int)Math.Round(m) % 12 + 12) % 12] + ((int)Math.Round(m) / 12 - 1);

        /// <summary>클로드에게 보낼 숫자·가사 묶음 (소리는 못 들으니 프로그램이 잰 값으로)</summary>
        public static string Facts(string lyrics, Song song, float[] vocal, Dsp.Analysis ana, bool useLyrics = true, bool useSong = true, bool useVocal = true)
        {
            var sb = new StringBuilder();
            var lines = LyricLines(lyrics);
            if (useLyrics && lines.Count > 0)
            {
                sb.AppendLine("## 가사 (줄 번호는 구간 이름을 뺀 가사 줄 순서)");
                int n = 0;
                foreach (var raw in (lyrics ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()))
                {
                    if (raw.Length == 0) continue;
                    if (raw.StartsWith("[") && raw.EndsWith("]")) { sb.AppendLine(raw); continue; }
                    n++; sb.AppendLine($"{n}: {raw}  ({Hangul(raw)}글자, 끝 글자 '{LastHangul(raw)}')");
                }
                var rep = lines.GroupBy(l => l).Where(g => g.Count() > 1).Select(g => $"'{g.Key}' {g.Count()}번").ToList();
                int rhyme = 0; for (int i = 1; i < lines.Count; i++) if (Vowel(LastHangul(lines[i])) >= 0 && Vowel(LastHangul(lines[i])) == Vowel(LastHangul(lines[i - 1]))) rhyme++;
                var counts = lines.Select(Hangul).ToList();
                sb.AppendLine($"- 가사 줄 {lines.Count}개 · 한 줄 글자 수 평균 {counts.Average():0.0} (가장 짧은 {counts.Min()} · 가장 긴 {counts.Max()})");
                sb.AppendLine($"- 같은 줄 반복: {(rep.Count > 0 ? string.Join(", ", rep.Take(6)) : "없음")}");
                sb.AppendLine($"- 이웃한 두 줄 끝 모음이 같은 곳(운): {rhyme}곳 / {Math.Max(0, lines.Count - 1)}곳");
                sb.AppendLine();
            }
            if (useSong && song != null)
            {
                double spb = song.SecPerBeat, total = song.TotalBars * 4 * spb;
                sb.AppendLine("## 작곡 (프로그램 작곡 기능으로 만든 것, 4/4박자)");
                sb.AppendLine($"- 장르 {song.Genre} · 분위기 {song.Mood} · 빠르기 {song.Bpm} BPM · 키 {Dsp.NoteShort[song.Key]} {(song.Minor ? "단조" : "장조")} · {song.TotalBars}마디 · 약 {(int)(total / 60)}분 {(int)(total % 60)}초");
                foreach (var s in song.Sections)
                {
                    double t0 = s.StartBar * 4 * spb;
                    var mel = song.Melody.Where(m => m.Beat >= s.StartBar * 4 && m.Beat < (s.StartBar + s.Bars) * 4).ToList();
                    string mr = mel.Count > 0 ? $" · 멜로디 {Mid(mel.Min(m => m.Midi))}~{Mid(mel.Max(m => m.Midi))} 평균 {Mid(mel.Average(m => m.Midi))} · 음 {mel.Count}개" : "";
                    sb.AppendLine($"- {s.Name}: {(int)(t0 / 60)}:{(int)(t0 % 60):00}부터 {s.Bars}마디 · 코드 {string.Join(" ", s.Chords ?? new string[0])}{mr}");
                }
                var ch = song.Sections.FirstOrDefault(s => s.Name.Contains("후렴"));
                sb.AppendLine("- 첫 후렴 시작: " + (ch != null ? $"{ch.StartBar * 4 * spb:0}초" : "후렴 없음"));
                var intro = song.Sections.FirstOrDefault(s => s.Name == "인트로");
                sb.AppendLine("- 노래(목소리) 시작 전 인트로: " + (intro != null ? $"{intro.Bars * 4 * spb:0}초" : "없음"));
                if (song.Melody.Count > 0)
                {
                    int lo = song.Melody.Min(m => m.Midi), hi = song.Melody.Max(m => m.Midi);
                    var jumps = song.Melody.Zip(song.Melody.Skip(1), (a, b) => Math.Abs(b.Midi - a.Midi)).ToList();
                    sb.AppendLine($"- 멜로디 전체 음역 {Mid(lo)}~{Mid(hi)} ({hi - lo}반음) · 이웃 음 사이 평균 {jumps.DefaultIfEmpty(0).Average():0.0}반음 · 큰 도약(7반음 넘게) {jumps.Count(j => j > 7)}번");
                }
                sb.AppendLine();
            }
            if (useVocal && vocal != null && vocal.Length > SR && ana != null)
            {
                sb.AppendLine("## 내 녹음(편집한 목소리) — 프로그램이 잰 값");
                sb.AppendLine($"- 길이 {(int)(ana.Seconds / 60)}분 {(int)(ana.Seconds % 60)}초 · 목소리가 나는 비율 {ana.VoicedRatio * 100:0}%");
                sb.AppendLine($"- 키(추정) {Dsp.NoteShort[ana.Key]} {(ana.IsMinor ? "단조" : "장조")} (확실한 정도 {ana.KeyConf:0.00})" + (song != null ? $" · 작곡 키 {Dsp.NoteShort[song.Key]}와 {(ana.Key == song.Key ? "같음" : "다름")}" : ""));
                sb.AppendLine($"- 음정: 가장 가까운 음에서 평균 {ana.CentsOff:0}센트 어긋남 (100센트 = 반음, 20 안이면 잘 맞음)");
                if (ana.HighMidi > 0) sb.AppendLine($"- 실제로 낸 음역 {Mid(ana.LowMidi)}~{Mid(ana.HighMidi)}");
                sb.AppendLine($"- 박자: 빠르기(추정) {(ana.Bpm > 0 ? ana.Bpm.ToString("0") + " BPM" : "모름")}" + (song != null ? $" (작곡 {song.Bpm})" : "") + $" · 박자 칸에서 평균 {ana.TimingMs:0}ms 어긋남 (30 안이면 잘 맞음) · 음 시작 {ana.Onsets}개");
                sb.AppendLine($"- 크기: 통합 크기 {Lufs(vocal):0.0} LUFS(모노 기준) · 최고값 {ana.PeakDb:0.0} dBFS · 소리 찢어짐(클리핑) {ana.Clips}곳");
                sb.AppendLine($"- 목소리 평균 {ana.VoiceDb:0} dB · 쉬는 곳 잡음 {ana.NoiseDb:0} dB (목소리와 차이 {ana.VoiceDb - ana.NoiseDb:0} dB, 40 넘으면 깨끗)");
                sb.AppendLine();
            }
            if (sb.Length == 0) sb.AppendLine("(점검할 가사·작곡·녹음이 없음)");
            return sb.ToString().TrimEnd();
        }

        public const string System = "너는 한국 음원 시장을 잘 아는 현업 작사가·작곡가·편곡가·믹싱 엔지니어·A&R 팀이다. 쉬운 한국어로 짧게, 정해진 양식으로만 답한다.";

        /// <summary>점검 요청 글 (PC는 클로드에게, 폰은 복사해서 클로드 앱에 붙여 넣기)</summary>
        public static string Prompt(string facts, bool web, string ask, bool forApp = false)
        {
            var sb = new StringBuilder();
            if (forApp) sb.AppendLine("너는 한국 음원 시장을 잘 아는 현업 작사가·작곡가·편곡가·믹싱 엔지니어·A&R 팀이야.");
            sb.AppendLine("내가 직접 쓴 가사, 직접 만든 곡, 직접 부른 녹음을 음원으로 낸다고 생각하고 기본 점검해 줘.");
            sb.AppendLine("너는 소리를 직접 듣지 못하니, 아래 '프로그램이 잰 숫자'와 가사·코드 정보만 근거로 판단해. 숫자로 알 수 없는 것은 '들어 보고 확인'이라고 써.");
            sb.AppendLine(web
                ? "2026년 지금 사람들이 좋아하는 흐름(한국 음원 차트·스포티파이·숏폼에서 뜨는 곡의 길이, 첫 후렴까지 걸리는 시간, 빠르기, 장르, 가사 경향)은 웹 검색을 2~3번만 해서 확인하고, 근거 출처 이름을 짧게 적어."
                : "2026년 요즘 흐름은 네가 아는 최근 흐름으로 판단하되, 확실하지 않은 것은 '확인 필요'라고 써.");
            sb.AppendLine("지킬 것:");
            sb.AppendLine("- 이 곡은 내 곡이다. 특정 곡·가수를 따라 하라거나 그 멜로디·가사를 가져오라는 조언은 하지 마. 다른 노래 가사를 인용하지 마. 장르의 일반적인 특징으로만 설명해.");
            sb.AppendLine("- 사장님이 바로 고칠 수 있게 구체적으로: 어느 줄·어느 구간·몇 초·어떤 숫자로. 칭찬은 한 줄만.");
            sb.AppendLine("- 쉬운 한국어 짧은 문장. 전문 용어는 괄호로 쉽게 풀어.");
            sb.AppendLine("- 각 줄 끝에 고칠 곳 표시를 하나만 붙여: {작사:줄번호} {작곡} {편집:음정} {편집:박자} {편집:음색} {편집:느낌} {편집:잡음} {편집:크기} {편집:숨소리} 중 하나. 해당 없으면 붙이지 마.");
            sb.AppendLine();
            sb.AppendLine("답은 이 양식 그대로 (대괄호 제목 그대로, 항목은 '- '로 시작):");
            sb.AppendLine("[점수]\n요즘흐름=숫자(0~10)\n가사=숫자\n작곡편곡=숫자\n녹음믹스=숫자\n완성도=숫자");
            sb.AppendLine("[먼저 고칠 3가지]\n- 가장 효과 큰 것부터 3줄");
            sb.AppendLine("[① 요즘 흐름과 맞나]\n- 장르·곡 길이·첫 후렴까지 시간·인트로 길이·빠르기를 2026년 흐름과 비교 3~5줄");
            sb.AppendLine("[② 작사가 눈으로 고칠 곳]\n- 훅(귀에 남는 한 줄), 반복, 발음(부르기 어려운 받침·소리), 운율, 뻔한 표현을 3~6줄. 고친 예시 문장을 함께");
            sb.AppendLine("[③ 작곡가·편곡가 눈으로 고칠 곳]\n- 코드 진행, 멜로디(후렴이 1절보다 올라가는지, 도약), 구성, 음역을 3~6줄");
            sb.AppendLine("[④ 음원으로 낸다면 녹음·믹스]\n- 음정, 박자, 크기(음원 사이트는 보통 -14 LUFS 안팎으로 맞춰 재생), 잡음, 찢어짐을 3~5줄");
            sb.AppendLine("[⑤ 넣으면 좋은 것]\n- 2~4줄");
            sb.AppendLine("[한 줄 총평]\n- 한 줄");
            if (!string.IsNullOrWhiteSpace(ask)) { sb.AppendLine(); sb.AppendLine("내가 특히 궁금한 것: " + ask.Trim() + " (해당하는 칸에 답해 줘)"); }
            sb.AppendLine();
            sb.AppendLine("=== 프로그램이 잰 숫자와 가사 ===");
            sb.AppendLine(facts);
            return sb.ToString();
        }

        static readonly Regex Tag = new Regex(@"\{(작사:\d+|작곡|편집:[가-힣]+)\}");

        public static Result Parse(string ans)
        {
            var r = new Result { Raw = ans ?? "" };
            string cur = null; List<Item> items = null;
            foreach (var raw0 in r.Raw.Replace("\r", "").Split('\n'))
            {
                var raw = raw0.Trim().Trim('*').Trim();
                if (raw.Length == 0) continue;
                var h = Regex.Match(raw, @"^#*\s*\[(.+?)\]\s*$");
                if (h.Success)
                {
                    cur = h.Groups[1].Value.Trim(); items = new List<Item>();
                    if (cur.Contains("먼저")) r.Top = items;
                    else if (!cur.Contains("점수") && !cur.Contains("총평")) r.Parts.Add((cur, items));
                    continue;
                }
                if (cur == null) continue;
                if (cur.Contains("점수"))
                {
                    var m = Regex.Match(raw, @"^-?\s*([가-힣·\s]+?)\s*[=:]\s*(\d+)");
                    if (m.Success) { var nm = m.Groups[1].Value.Replace(" ", "").Replace("·", ""); r.Scores.Add((nm, Math.Max(0, Math.Min(10, int.Parse(m.Groups[2].Value))))); }
                    continue;
                }
                var t = Regex.Replace(raw, @"^(-|•|·|\d+[.)])\s*", "");
                t = Regex.Replace(t, @"\[([^\]]+)\]\((https?://[^)\s]+)\)", "$1 $2 "); // 출처 링크: 이름 + 주소(누르면 열림)
                t = t.Replace("**", "").Replace("  ", " ");
                if (cur.Contains("총평")) { r.OneLine = (r.OneLine + " " + t).Trim(); continue; }
                var tg = Tag.Match(t); string go = tg.Success ? tg.Groups[1].Value : null;
                t = Tag.Replace(t, "").Trim();
                if (t.Length > 0) items.Add(new Item { Text = t, Go = go });
            }
            return r;
        }

        /// <summary>읽기 쉬운 결과 글</summary>
        public static string Pretty(Result r)
        {
            var sb = new StringBuilder();
            if (r.Scores.Count > 0) sb.AppendLine("■ 점수 (10점 만점): " + string.Join(" · ", r.Scores.Select(s => $"{s.Name} {s.Score}")));
            if (r.OneLine.Length > 0) sb.AppendLine("■ 한 줄 총평: " + r.OneLine);
            if (r.Top.Count > 0) { sb.AppendLine(); sb.AppendLine("■ 먼저 고칠 3가지"); int i = 0; foreach (var it in r.Top) sb.AppendLine($"  {++i}. {it.Text}" + (it.Go != null ? $"  (→ {GoName(it.Go)})" : "")); }
            foreach (var p in r.Parts) { sb.AppendLine(); sb.AppendLine("■ " + p.Title); foreach (var it in p.Items) sb.AppendLine("  · " + it.Text + (it.Go != null ? $"  (→ {GoName(it.Go)})" : "")); }
            if (r.Scores.Count == 0 && r.Top.Count == 0 && r.Parts.Count == 0) sb.Append(r.Raw);
            return sb.ToString().TrimEnd();
        }

        public static Task<string> Ask(string facts, bool web, string ask) =>
            ClaudeCli.Ask(Prompt(facts, web, ask), System, web ? 480 : 300, web ? "WebSearch" : "");
    }
}
