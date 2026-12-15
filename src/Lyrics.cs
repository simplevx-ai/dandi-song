using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Dandi
{
    /// <summary>키워드만 넣으면 가사를 만들어 주는 내장 작사 (인터넷·돈 필요 없음)</summary>
    static class Lyricist
    {
        public static readonly string[] Structures = { "1절-후렴 (짧게)", "1절-후렴-2절-후렴 (보통)", "1절-후렴-2절-후렴-브릿지-후렴 (길게)" };

        // ── 받침에 따라 조사 고르기 ──
        public static bool HasBatchim(string w)
        {
            if (string.IsNullOrEmpty(w)) return false; char c = w[w.Length - 1];
            if (c >= 0xAC00 && c <= 0xD7A3) return (c - 0xAC00) % 28 != 0;
            return "lmnrLMNR136780".IndexOf(c) >= 0;
        }
        public static string J(string w, string pair)
        {
            var p = pair.Split('/');
            if (pair == "으로/로") { char c = w[w.Length - 1]; bool rieul = c >= 0xAC00 && (c - 0xAC00) % 28 == 8; return w + (HasBatchim(w) && !rieul ? "으로" : "로"); }
            if (pair == "이여/여") return w + (HasBatchim(w) ? "이여" : "여");
            return w + (HasBatchim(w) ? p[0] : p[1]);
        }

        static string EndClass(string line)
        {
            var t = line.TrimEnd(' ', '.', '!', '?', '~', ')', '(').Replace("(yeah)", "").TrimEnd();
            if (t.Length == 0) return "";
            char c = t[t.Length - 1];
            if (c < 0xAC00 || c > 0xD7A3) return c.ToString();
            int v = ((c - 0xAC00) % 588) / 28; // 모음 번호
            int[] a = { 0, 2, 1, 3 }; // ㅏㅑㅐㅒ
            if (v == 0 || v == 2 || v == 9) return "아"; if (v == 4 || v == 6) return "어"; if (v == 20) return "이";
            if (v == 1 || v == 5 || v == 3 || v == 7) return "애"; if (v == 8 || v == 12) return "오"; if (v == 13 || v == 17) return "우";
            return "기타" + v;
        }

        class Bank { public string[] Time, Place, Noun, Feel; }
        static readonly Dictionary<string, Bank> Banks = new Dictionary<string, Bank>
        {
            ["밝음"] = new Bank { Time = new[] { "아침", "햇살 좋은 오후", "주말 아침", "봄날 오후" }, Place = new[] { "골목길", "공원", "옥상", "바닷가" }, Noun = new[] { "햇살", "웃음", "바람", "꽃잎", "하늘" }, Feel = new[] { "반짝이는", "따뜻한", "눈부신" } },
            ["설렘"] = new Bank { Time = new[] { "첫눈 오는 밤", "퇴근길", "늦은 저녁", "어느 봄날" }, Place = new[] { "카페 창가", "버스 정류장", "횡단보도", "너의 집 앞" }, Noun = new[] { "두근거림", "눈빛", "미소", "향기" }, Feel = new[] { "수줍은", "간지러운", "달콤한" } },
            ["잔잔"] = new Bank { Time = new[] { "새벽", "조용한 밤", "비 갠 오후", "늦은 오후" }, Place = new[] { "창가", "오래된 방", "강변", "작은 골목" }, Noun = new[] { "불빛", "노을", "숨결", "커피 향" }, Feel = new[] { "고요한", "포근한", "느린" } },
            ["슬픔"] = new Bank { Time = new[] { "비 오는 밤", "늦은 새벽", "차가운 겨울", "그날 밤" }, Place = new[] { "텅 빈 방", "그 골목", "정류장", "우리 자리" }, Noun = new[] { "눈물", "그림자", "빈자리", "추억" }, Feel = new[] { "아픈", "흐릿한", "시린" } },
            ["신남"] = new Bank { Time = new[] { "금요일 밤", "한여름", "오늘 밤", "주말 밤" }, Place = new[] { "무대 위", "거리", "바닷가", "도시 한가운데" }, Noun = new[] { "리듬", "불빛", "함성", "파도" }, Feel = new[] { "뜨거운", "신나는", "멈출 수 없는" } },
            ["웅장"] = new Bank { Time = new[] { "동트는 새벽", "폭풍 속", "마지막 밤", "새로운 아침" }, Place = new[] { "끝없는 길", "높은 산", "거친 바다", "광야" }, Noun = new[] { "깃발", "약속", "별빛", "심장" }, Feel = new[] { "뜨거운", "굳센", "거대한" } },
        };

        // A=어느 분위기나, P=밝은 쪽, S=슬프거나 잔잔한 쪽
        static readonly (string t, char m)[] VerseT =
        {
            ("{time}, {place}에 서서", 'A'), ("{k}{을} 가만히 불러 봐", 'A'), ("{feel} {n} 사이로 네가 보여", 'A'),
            ("아무 말 없이 {n}만 바라봐", 'S'), ("그때 우리 {k} 얘기를 했지", 'A'), ("{n} 같던 너의 웃음이 생각나", 'A'),
            ("내 맘속 {k}{은} 아직 그대로야", 'A'), ("{time}마다 {k}{이} 찾아와", 'A'), ("한 걸음씩 {k}에게 걸어가", 'P'),
            ("{feel} 바람이 나를 스쳐 가", 'A'), ("멈춰 있던 시간이 다시 흘러", 'P'), ("{n} 하나 손에 꼭 쥐고서", 'A'),
            ("너 없는 {place}{은} 너무 넓어", 'S'), ("괜히 웃다가 또 울컥하지", 'S'), ("{k} 생각에 잠 못 드는 밤이지", 'A'),
            ("{k2}{와} 함께 걷던 그 길", 'A'), ("{k2} 냄새가 아직 남아 있어", 'S'), ("{k2}{을} 품고 오늘을 달려", 'P'),
            ("숨겨 둔 말이 입가에 맴돌아", 'A'), ("{place} 위로 {n}{이} 내려와", 'A'), ("발끝까지 {n}{이} 차올라", 'P'),
            ("익숙한 노래가 흘러나와", 'A'), ("지워도 자꾸만 떠올라", 'S'), ("두 손을 펴고 크게 외쳐", 'P'),
        };
        static readonly (string t, char m)[] HookT =
        {
            ("{k}, {k}, 내 노래가 돼 줘", 'A'), ("{k}{이} 부르면 난 달려가", 'P'), ("오늘도 난 {k}{을} 노래해", 'A'),
            ("{feel} {k}, 그게 바로 너야", 'A'), ("잊지 마, 우리의 {k}", 'A'), ("{k}{을} 안고 날아올라", 'P'),
            ("{k}{을} 놓지 못해 난", 'S'), ("다시 한 번 {k}, 그 자리로", 'A'), ("{n}처럼 빛나는 {k}", 'P'),
            ("내 맘 가득 {k}{이} 번져가", 'A'), ("{k} 하나면 충분해", 'A'), ("아직도 {k}{이} 나를 불러", 'S'),
        };
        static readonly (string t, char m)[] ChorusFill =
        {
            ("너에게 닿을 때까지", 'A'), ("이 밤이 끝나지 않게", 'A'), ("세상이 멈춘 것처럼", 'A'), ("멀어져도 난 여기 있어", 'S'),
            ("두 눈을 감아도 보여", 'A'), ("함께라면 두렵지 않아", 'P'), ("{feel} 우리의 노래", 'A'), ("한 번 더 안아 줄래", 'S'),
        };
        static readonly string[] BridgeT =
        {
            "혹시 언젠가 다시 만나면", "웃으며 {k}{을} 말할게", "{feel} 그날의 {n}처럼", "끝이 아닌 시작이라고",
            "돌아보면 다 {k}였어", "조금 늦어도 괜찮아", "이 노래가 닿기를", "{k2}{을} 기억해 줘",
        };

        public class Options { public string Keywords = "", Mood = "잔잔", Genre = "발라드", Structure = Structures[1]; public int Seed = 1; public bool Rhyme = true; }

        public static string Write(Options o)
        {
            var r = new Random(o.Seed * 131 + (o.Keywords ?? "").GetHashCode() % 997);
            var keys = (o.Keywords ?? "").Split(new[] { ',', '，', '/', '·', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList();
            if (keys.Count == 0) keys.Add("너");
            string k = keys[0], k2 = keys.Count > 1 ? keys[1] : keys[0], k3 = keys.Count > 2 ? keys[2] : k2;
            var bank = Banks.ContainsKey(o.Mood) ? Banks[o.Mood] : Banks["잔잔"];
            char mood = o.Mood == "슬픔" || o.Mood == "잔잔" ? 'S' : 'P';
            var used = new HashSet<string>();

            string Fill(string t, string kk)
            {
                string Pick(string[] a) => a[r.Next(a.Length)];
                t = t.Replace("{time}", Pick(bank.Time)).Replace("{place}", Pick(bank.Place)).Replace("{n}", Pick(bank.Noun)).Replace("{feel}", Pick(bank.Feel));
                foreach (var (slot, w) in new[] { ("{k}", kk), ("{k2}", k2) })
                    foreach (var (mk, j) in new[] { ("을", "을/를"), ("이", "이/가"), ("은", "은/는"), ("와", "과/와") })
                        t = t.Replace(slot + "{" + mk + "}", J(w, j)); // 받침 있으면 앞(라면과), 없으면 뒤(바다와)
                t = t.Replace("{k}", kk).Replace("{k2}", k2);
                // 남은 조사 자리(예: {n}{이})
                t = System.Text.RegularExpressions.Regex.Replace(t, @"(\S+)\{(을|이|은|와)\}", m =>
                {
                    string w = m.Groups[1].Value; string pair = m.Groups[2].Value switch { "을" => "을/를", "이" => "이/가", "은" => "은/는", _ => "과/와" };
                    return J(w, pair);
                });
                return t;
            }

            List<string> Lines((string t, char m)[] src, int n, string kk, bool rhyme)
            {
                var c = src.Where(x => x.m == 'A' || x.m == mood).OrderBy(_ => r.Next()).ToList();
                var res = new List<string>();
                while (res.Count < n && c.Count > 0)
                {
                    (string t, char m) pick = c[0];
                    if (rhyme && res.Count % 2 == 1)
                    {
                        string want = EndClass(res[res.Count - 1]);
                        var same = c.FirstOrDefault(x => EndClass(Fill(x.t, kk)) == want);
                        if (same.t != null) pick = same;
                    }
                    c.Remove(pick);
                    var line = Fill(pick.t, kk);
                    if (used.Add(line)) res.Add(line);
                }
                return res;
            }

            var verse1 = Lines(VerseT, 4, k, o.Rhyme);
            var verse2 = Lines(VerseT, 4, k3, o.Rhyme);
            var hooks = Lines(HookT, 2, k, false);
            var fills = Lines(ChorusFill, 2, k, false);
            var chorus = new List<string> { hooks[0], fills[0], hooks.Count > 1 ? hooks[1] : hooks[0], fills.Count > 1 ? fills[1] : fills[0] };
            if (o.Genre == "트로트") chorus[0] = "아~ " + J(k, "이여/여") + ", " + chorus[0];
            if (o.Genre == "댄스팝") chorus.Add("Oh-oh-oh, " + k + " 오늘 밤");
            if (o.Genre == "힙합") { verse1 = verse1.Select((l, i) => i % 2 == 1 ? l + " (yeah)" : l).ToList(); verse2 = verse2.Select((l, i) => i % 2 == 1 ? l + " (yeah)" : l).ToList(); }
            var bridge = BridgeT.OrderBy(_ => r.Next()).Take(4).Select(b => Fill(b, k)).ToList();

            var sb = new StringBuilder();
            void Sec(string name, List<string> ls) { sb.AppendLine("[" + name + "]"); foreach (var l in ls) sb.AppendLine(l); sb.AppendLine(); }
            Sec("1절", verse1); Sec("후렴", chorus);
            if (!o.Structure.StartsWith("1절-후렴 ")) { Sec("2절", verse2); Sec("후렴", chorus); }
            if (o.Structure.Contains("브릿지")) { Sec("브릿지", bridge); Sec("후렴", chorus); }
            return sb.ToString().TrimEnd();
        }

        /// <summary>줄마다 글자 수(= 부를 음 개수) 붙여서 보여주기</summary>
        public static string CountReport(string lyrics)
        {
            var sb = new StringBuilder();
            foreach (var raw in (lyrics ?? "").Replace("\r", "").Split('\n'))
            {
                var l = raw.Trim(); if (l.Length == 0) continue;
                if (l.StartsWith("[")) { sb.AppendLine(l); continue; }
                int n = Composer.Syllables(l).Count;
                string tip = n > 14 ? "  ← 길어요(빠르게 불러야 함)" : n < 5 ? "  ← 짧아요(길게 끌어도 좋음)" : "";
                sb.AppendLine($"  {n,2}글자  {l}{tip}");
            }
            return sb.ToString();
        }
    }

    /// <summary>집 PC에 로그인된 클로드(사장님 계정)로 묻기 — 따로 돈이나 키가 들지 않음</summary>
    static class ClaudeCli
    {
        public static string FindExe()
        {
            var cands = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe") };
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (d.Trim().Length > 0) { cands.Add(Path.Combine(d.Trim(), "claude.exe")); cands.Add(Path.Combine(d.Trim(), "claude.cmd")); }
            try
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Claude-Data");
                if (Directory.Exists(root)) cands.AddRange(Directory.GetFiles(root, "claude.exe", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTime));
            }
            catch { }
            return cands.FirstOrDefault(File.Exists);
        }

        public static Task<string> Ask(string prompt, string system, int timeoutSec = 240, string tools = "")
        {
            return Task.Run(() =>
            {
                var exe = FindExe();
                if (exe == null) throw new Exception("이 PC에서 클로드(claude.exe)를 찾지 못했습니다. 집 PC처럼 Claude Code가 설치된 PC에서 써 주세요. 내장 작사·작곡은 그대로 됩니다.");
                var work = Path.Combine(Path.GetTempPath(), "DandiSong_claude"); Directory.CreateDirectory(work);
                var psi = new ProcessStartInfo(exe)
                {
                    Arguments = "-p --output-format text --setting-sources project --tools \"" + tools + "\"" + (tools.Length > 0 ? " --allowedTools \"" + tools + "\"" : "") + " --append-system-prompt \"" + system.Replace("\"", "'") + "\"",
                    UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true, WorkingDirectory = work,
                };
                using (var p = Process.Start(psi))
                {
                    var w = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)); w.Write(prompt); w.Close();
                    var outT = p.StandardOutput.ReadToEndAsync(); var errT = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(); } catch { } throw new Exception("클로드 답이 " + timeoutSec + "초 안에 오지 않았습니다. 잠시 뒤 다시 눌러 주세요."); }
                    var o = outT.Result.Trim();
                    if (p.ExitCode != 0 || o.Length < 5) throw new Exception("클로드가 답하지 못했습니다: " + (o.Length > 0 ? o : errT.Result).Trim().Split('\n')[0]);
                    return o;
                }
            });
        }

        public const string LyricSystem = "너는 한국어 노랫말 작사가다. 설명·인사·따옴표 없이 가사만 쓴다. 구간 이름은 [1절] [후렴] [2절] [브릿지]처럼 대괄호로 쓴다.";

        public static string LyricPrompt(Lyricist.Options o, string extra) =>
            $"다음 조건으로 노래 가사를 써 줘.\n- 키워드: {o.Keywords}\n- 분위기: {o.Mood}\n- 장르: {o.Genre}\n- 구성: {o.Structure}\n" +
            "- 한 줄은 8~13글자 정도로 부르기 쉽게\n- 후렴은 첫 줄에 핵심 키워드를 넣고, 후렴이 다시 나올 때는 같은 가사로\n- 줄 끝 소리를 두 줄씩 맞춰(운) 리듬감 있게\n- 뻔한 말보다 장면이 그려지는 말\n" +
            (string.IsNullOrWhiteSpace(extra) ? "" : "- 추가 바람: " + extra + "\n") + "가사만 써.";

        public const string IdeaSystem = "너는 작곡가다. 답은 정해진 한 줄 양식과 짧은 설명만 쓴다.";

        public static string IdeaPrompt(string idea) =>
            "아래 아이디어에 맞는 노래 설정을 골라 줘.\n아이디어: " + idea + "\n\n" +
            "첫 줄은 반드시 이 양식 그대로: 장르=(발라드|댄스팝|트로트|힙합|록|어쿠스틱|시티팝|R&B);분위기=(밝음|설렘|잔잔|슬픔|신남|웅장);빠르기=숫자;키=(C|C#|D|D#|E|F|F#|G|G#|A|A#|B);단조=(예|아니오);코드=코드4~8개 공백으로(예: C G Am F)\n" +
            "둘째 줄부터 왜 이렇게 골랐는지 쉬운 한국어로 3줄 이내.";

        public static List<string> ApplyIdea(string answer, SongIdea idea)
        {
            var notes = new List<string>();
            var line = answer.Replace("\r", "").Split('\n').FirstOrDefault(l => l.Contains("장르=")) ?? "";
            foreach (var part in line.Split(';'))
            {
                var kv = part.Split(new[] { '=' }, 2); if (kv.Length < 2) continue;
                string key = kv[0].Trim(), v = kv[1].Trim().Trim('`', '*', ' ');
                switch (key)
                {
                    case "장르": if (Composer.Genres.Contains(v)) { idea.Genre = v; notes.Add("장르 " + v); } break;
                    case "분위기": if (Composer.Moods.Contains(v)) { idea.Mood = v; notes.Add("분위기 " + v); } break;
                    case "빠르기": if (int.TryParse(new string(v.TakeWhile(char.IsDigit).ToArray()), out int b) && b >= 50 && b <= 200) { idea.Bpm = b; notes.Add("빠르기 " + b); } break;
                    case "키": { int kk = Array.IndexOf(Dsp.NoteShort, v.ToUpper().Replace("M", "").Trim()); if (kk >= 0) { idea.Key = kk; notes.Add("키 " + v); } } break;
                    case "단조": idea.Minor = v.StartsWith("예") ? 1 : 0; break;
                    case "코드": idea.CustomChords = v; notes.Add("코드 " + v); break;
                }
            }
            return notes;
        }
    }
}
