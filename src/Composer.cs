using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Dandi
{
    class Note { public double Beat, Len; public int Midi; public float Vel = 0.8f; public string Syl; }

    class Section { public string Name; public int Bars, StartBar; public int[] Degrees; public string[] Chords; public string[] Lines; }

    class SongIdea
    {
        public string Genre = "발라드", Mood = "잔잔", Voice = "남자";
        public int Bpm = 0;             // 0 = 장르 추천값
        public int Key = -1;            // -1 = 자동
        public int Minor = -1;          // -1 자동, 0 장조, 1 단조
        public string Length = "보통";  // 짧게/보통/길게
        public int Seed = 1;
        public string Lyrics = "";      // 있으면 가사 줄 수·글자 수에 맞춰 멜로디
        public double LowMidi = 0, HighMidi = 0; // 내 녹음 음역(있으면 맞춤)
        public string CustomChords = ""; // "C G Am F" 처럼 직접(있으면 우선)
    }

    class Song
    {
        public SongIdea Idea; public string Genre, Mood; public int Bpm, Key; public bool Minor;
        public List<Section> Sections = new List<Section>();
        public List<Note> Melody = new List<Note>(), Chords = new List<Note>(), Bass = new List<Note>(), Drums = new List<Note>();
        public int TotalBars;
        public string Summary, Chart;
        public double SecPerBeat => 60.0 / Bpm;
    }

    static class Composer
    {
        public static readonly string[] Genres = { "발라드", "댄스팝", "트로트", "힙합", "록", "어쿠스틱", "시티팝", "R&B" };
        public static readonly string[] Moods = { "밝음", "설렘", "잔잔", "슬픔", "신남", "웅장" };
        public static readonly string[] Lengths = { "짧게(약 1분)", "보통(약 2분)", "길게(약 3분)" };

        public static readonly Dictionary<string, string> GenreHelp = new Dictionary<string, string>
        {
            ["발라드"] = "느린 피아노 노래. 감정을 길게 끌며 부르기 좋음. 추천 빠르기 68~78",
            ["댄스팝"] = "쿵쿵 4박 킥, 밝고 신나는 노래. 추천 빠르기 118~128",
            ["트로트"] = "쿵짝 쿵짝 2박 느낌, 꺾는 맛. 단조가 잘 어울림. 추천 빠르기 120~130",
            ["힙합"] = "붐뱁 드럼 위에 랩·노래. 추천 빠르기 86~96",
            ["록"] = "기타 소리, 힘 있게 지르는 노래. 추천 빠르기 120~140",
            ["어쿠스틱"] = "통기타 치며 부르는 느낌. 추천 빠르기 90~110",
            ["시티팝"] = "세련된 7화음, 통통 튀는 베이스. 추천 빠르기 100~115",
            ["R&B"] = "부드럽고 끈적한 그루브. 추천 빠르기 70~85",
        };

        static int DefaultBpm(string g, string mood, Random r)
        {
            int b = g switch { "발라드" => 72, "댄스팝" => 122, "트로트" => 126, "힙합" => 90, "록" => 128, "어쿠스틱" => 98, "시티팝" => 106, "R&B" => 76, _ => 100 };
            if (mood == "신남") b += 8; else if (mood == "잔잔" || mood == "슬픔") b -= 6;
            return b + r.Next(-2, 3);
        }

        // 분위기별 코드 진행 (음계 몇 번째 화음인지)
        static int[][] Progs(string mood, bool minor, string genre)
        {
            if (minor)
            {
                if (genre == "트로트") return new[] { new[] { 1, 4, 5, 1 }, new[] { 1, 1, 4, 5 }, new[] { 1, 6, 4, 5 } };
                return mood switch
                {
                    "웅장" => new[] { new[] { 1, 6, 3, 7 }, new[] { 6, 7, 1, 1 }, new[] { 1, 7, 6, 5 } },
                    "신남" => new[] { new[] { 1, 6, 7, 1 }, new[] { 1, 7, 6, 7 } },
                    _ => new[] { new[] { 1, 6, 3, 7 }, new[] { 1, 4, 7, 3 }, new[] { 6, 7, 1, 1 }, new[] { 1, 7, 6, 5 } },
                };
            }
            return mood switch
            {
                "밝음" => new[] { new[] { 1, 5, 6, 4 }, new[] { 1, 4, 5, 1 }, new[] { 1, 6, 4, 5 } },
                "설렘" => new[] { new[] { 4, 5, 3, 6 }, new[] { 4, 5, 6, 1 }, new[] { 1, 3, 4, 5 } },
                "잔잔" => new[] { new[] { 1, 3, 4, 5 }, new[] { 1, 6, 2, 5 }, new[] { 4, 1, 4, 5 } },
                "슬픔" => new[] { new[] { 6, 4, 1, 5 }, new[] { 1, 5, 6, 3, 4, 1, 4, 5 }, new[] { 6, 5, 4, 3 } },
                "신남" => new[] { new[] { 1, 5, 6, 4 }, new[] { 6, 4, 1, 5 }, new[] { 4, 5, 1, 1 } },
                "웅장" => new[] { new[] { 6, 4, 1, 5 }, new[] { 1, 5, 6, 4 }, new[] { 4, 5, 6, 6 } },
                _ => new[] { new[] { 1, 5, 6, 4 } },
            };
        }

        static bool Sevenths(string g) => g == "시티팝" || g == "R&B" || g == "힙합";

        public static int[] ChordNotes(int key, bool minor, int degree, bool seventh)
        {
            var sc = minor ? Dsp.Minor : Dsp.Major; int d = degree - 1;
            var l = new List<int>();
            for (int k = 0; k < (seventh ? 4 : 3); k++) { int idx = d + 2 * k; l.Add(key + sc[idx % 7] + 12 * (idx / 7)); }
            if (minor && degree == 5) l[1] += 1; // 단조의 5번 화음은 장3화음(이끈음)으로
            return l.ToArray();
        }

        public static string ChordName(int[] notes)
        {
            int root = notes[0] % 12, third = notes[1] - notes[0], fifth = notes[2] - notes[0];
            string q = third == 3 ? (fifth == 6 ? "dim" : "m") : "";
            if (notes.Length > 3) { int sev = notes[3] - notes[0]; q += sev == 11 ? (q == "" ? "maj7" : "(maj7)") : "7"; if (q == "dim7") q = "m7b5"; }
            return Dsp.NoteShort[root] + q;
        }

        /// <summary>"C G Am F" 같은 글자 코드 → 음들</summary>
        public static int[] ParseChord(string s)
        {
            s = s.Trim(); if (s.Length == 0) return null;
            int root = Array.IndexOf(Dsp.NoteShort, s.Length > 1 && (s[1] == '#' || s[1] == 'b') ? s.Substring(0, 2).Replace("Db", "C#").Replace("Eb", "D#").Replace("Gb", "F#").Replace("Ab", "G#").Replace("Bb", "A#") : s.Substring(0, 1).ToUpper());
            if (root < 0) return null;
            string q = s.Substring(s.Length > 1 && (s[1] == '#' || s[1] == 'b') ? 2 : 1);
            bool m = q.StartsWith("m") && !q.StartsWith("maj"), dim = q.StartsWith("dim");
            var l = new List<int> { root + 48, root + 48 + (m || dim ? 3 : 4), root + 48 + (dim ? 6 : 7) };
            if (q.Contains("maj7")) l.Add(root + 59); else if (q.Contains("7")) l.Add(root + 58);
            return l.ToArray();
        }

        static int KeyFor(SongIdea idea, Random r)
        {
            if (idea.Key >= 0) return idea.Key;
            return idea.Voice == "여자" ? new[] { 0, 2, 4, 5, 7 }[r.Next(5)] : new[] { 7, 9, 10, 0, 2 }[r.Next(5)];
        }

        public static Song Compose(SongIdea idea)
        {
            var r = new Random(idea.Seed * 7919 + idea.Genre.GetHashCode() % 1000);
            var s = new Song { Idea = idea, Genre = idea.Genre, Mood = idea.Mood };
            s.Minor = idea.Minor == 1 || (idea.Minor == -1 && (idea.Genre == "트로트" || (idea.Mood == "슬픔" && r.Next(2) == 0) || (idea.Mood == "웅장" && r.Next(2) == 0)));
            s.Key = KeyFor(idea, r);
            s.Bpm = idea.Bpm > 0 ? idea.Bpm : DefaultBpm(idea.Genre, idea.Mood, r);
            bool sev = Sevenths(idea.Genre);

            // 구성
            var lyricSecs = ParseLyricSections(idea.Lyrics);
            var plan = new List<(string, int)>();
            int li = idea.Length.StartsWith("짧") ? 0 : idea.Length.StartsWith("길") ? 2 : 1;
            if (lyricSecs.Count > 0)
            {
                plan.Add(("인트로", 4));
                foreach (var ls in lyricSecs) plan.Add((ls.Name, Math.Max(4, ((ls.Lines.Length * 2 + 3) / 4) * 4)));
                plan.Add(("아웃트로", 4));
            }
            else if (li == 0) plan.AddRange(new[] { ("인트로", 4), ("1절", 8), ("후렴", 8), ("아웃트로", 4) });
            else if (li == 1) plan.AddRange(new[] { ("인트로", 4), ("1절", 8), ("후렴", 8), ("간주", 4), ("2절", 8), ("후렴", 8), ("아웃트로", 4) });
            else plan.AddRange(new[] { ("인트로", 4), ("1절", 8), ("전개", 4), ("후렴", 8), ("간주", 4), ("2절", 8), ("전개", 4), ("후렴", 8), ("브릿지", 8), ("후렴", 8), ("아웃트로", 4) });

            var progs = Progs(idea.Mood, s.Minor, idea.Genre);
            int[] verseP = progs[r.Next(progs.Length)], chorusP = progs[r.Next(progs.Length)];
            int[] bridgeP = s.Minor ? new[] { 6, 7, 3, 5 } : new[] { 4, 5, 3, 6 };
            int[][] custom = null;
            if (!string.IsNullOrWhiteSpace(idea.CustomChords))
            {
                custom = idea.CustomChords.Split(new[] { ' ', ',', '-', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(ParseChord).Where(c => c != null).ToArray();
                if (custom.Length == 0) custom = null;
            }
            int bar = 0;
            foreach (var (name, bars) in plan)
            {
                var sec = new Section { Name = name, Bars = bars, StartBar = bar };
                var p = name.Contains("후렴") ? chorusP : name.Contains("브릿지") || name.Contains("전개") ? bridgeP : verseP;
                sec.Degrees = new int[bars]; sec.Chords = new string[bars];
                for (int b = 0; b < bars; b++)
                {
                    int[] notes;
                    if (custom != null) { notes = custom[b % custom.Length]; sec.Degrees[b] = 0; }
                    else { sec.Degrees[b] = p[b % p.Length]; if (name == "아웃트로" && b == bars - 1) sec.Degrees[b] = 1; notes = ChordNotes(s.Key + 48, s.Minor, sec.Degrees[b], sev); }
                    sec.Chords[b] = ChordName(notes);
                }
                var lsec = lyricSecs.FirstOrDefault(x => x.Name == name && x.Lines != null && !x.Used);
                if (lsec != null) { sec.Lines = lsec.Lines; lsec.Used = true; }
                s.Sections.Add(sec); bar += bars;
            }
            s.TotalBars = bar;

            // 화음·베이스·드럼·멜로디
            foreach (var sec in s.Sections)
                for (int b = 0; b < sec.Bars; b++)
                {
                    int[] ch = custom != null ? custom[b % custom.Length] : ChordNotes(s.Key + 48, s.Minor, sec.Degrees[b], sev);
                    ArrangeBar(s, sec, b, ch, r);
                }
            MakeMelody(s, r);

            // 요약·코드표
            var sb = new StringBuilder();
            sb.AppendLine($"장르 {s.Genre} · 분위기 {s.Mood} · 빠르기 {s.Bpm} BPM · 키 {Dsp.NoteNames[s.Key]} {(s.Minor ? "단조" : "장조")} · {s.TotalBars}마디 · 약 {(int)(s.TotalBars * 4 * s.SecPerBeat)}초");
            s.Summary = sb.ToString().Trim();
            var cb = new StringBuilder();
            foreach (var sec in s.Sections)
            {
                cb.AppendLine($"[{sec.Name}] {sec.Bars}마디");
                for (int b = 0; b < sec.Bars; b += 4) cb.AppendLine("  | " + string.Join(" | ", sec.Chords.Skip(b).Take(4).Select(c => c.PadRight(6))) + " |");
                var mel = s.Melody.Where(n => n.Syl != null && n.Beat >= sec.StartBar * 4 && n.Beat < (sec.StartBar + sec.Bars) * 4).ToList();
                if (sec.Lines != null && mel.Count > 0)
                {
                    int k = 0;
                    foreach (var line in sec.Lines)
                    {
                        var syl = Syllables(line); var parts = new List<string>();
                        foreach (var c in syl) { if (k < mel.Count) parts.Add(c + "(" + SolfegeName(mel[k].Midi) + ")"); k++; }
                        cb.AppendLine("   ♪ " + string.Join(" ", parts));
                    }
                }
                cb.AppendLine();
            }
            s.Chart = cb.ToString();
            return s;
        }

        static string SolfegeName(int midi) { string[] so = { "도", "도#", "레", "레#", "미", "파", "파#", "솔", "솔#", "라", "라#", "시" }; return so[((midi % 12) + 12) % 12]; }

        class LyricSec { public string Name; public string[] Lines; public bool Used; }
        static List<LyricSec> ParseLyricSections(string lyrics)
        {
            var res = new List<LyricSec>();
            if (string.IsNullOrWhiteSpace(lyrics)) return res;
            LyricSec cur = null; var lines = new List<string>();
            foreach (var raw in lyrics.Replace("\r", "").Split('\n'))
            {
                var t = raw.Trim(); if (t.Length == 0) continue;
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    if (cur != null) { cur.Lines = lines.ToArray(); if (lines.Count > 0) res.Add(cur); }
                    var nm = t.Trim('[', ']').Trim();
                    if (nm.Contains("후렴") || nm.ToLower().Contains("chorus")) nm = "후렴"; else if (nm.Contains("브릿지") || nm.ToLower().Contains("bridge")) nm = "브릿지";
                    else if (nm.Contains("2")) nm = "2절"; else if (nm.Contains("1") || nm.Contains("절") || nm.ToLower().Contains("verse")) nm = "1절";
                    cur = new LyricSec { Name = nm }; lines = new List<string>();
                }
                else { if (cur == null) cur = new LyricSec { Name = "1절" }; lines.Add(t); }
            }
            if (cur != null) { cur.Lines = lines.ToArray(); if (lines.Count > 0) res.Add(cur); }
            // 같은 이름(예: 1절 두 번) 구분
            var seen = new HashSet<string>();
            foreach (var x in res) { if (x.Name == "1절" && seen.Contains("1절")) x.Name = "2절"; seen.Add(x.Name); }
            return res;
        }

        public static List<string> Syllables(string line) => line.Where(c => (c >= 0xAC00 && c <= 0xD7A3) || char.IsLetterOrDigit(c)).Select(c => c.ToString()).ToList();

        // ───────── 반주 패턴 ─────────
        static void ArrangeBar(Song s, Section sec, int b, int[] ch, Random r)
        {
            double t0 = (sec.StartBar + b) * 4.0; string g = s.Genre; bool intro = sec.Name == "인트로", outro = sec.Name == "아웃트로";
            bool lastBar = outro && b == sec.Bars - 1;
            int root = ch[0] % 12; int bassNote = 36 + root; if (bassNote > 45) bassNote -= 12;
            void C(double beat, double len, float v, params int[] ns) { foreach (var n in ns) s.Chords.Add(new Note { Beat = t0 + beat, Len = len, Midi = n, Vel = v }); }
            void B(double beat, double len, int m, float v = 0.85f) => s.Bass.Add(new Note { Beat = t0 + beat, Len = len, Midi = m, Vel = v });
            void D(double beat, int m, float v) => s.Drums.Add(new Note { Beat = t0 + beat, Len = 0.25, Midi = m, Vel = v });
            int[] up = ch.Select(n => n + 12).ToArray();
            if (lastBar) { C(0, 4, 0.7f, up); B(0, 4, bassNote); D(0, 36, 0.9f); D(0, 49, 0.6f); return; }
            bool drumsOn = !(intro && (g == "발라드" || g == "어쿠스틱" || g == "R&B")) && !(sec.Name.Contains("1절") && b < 4 && g == "발라드");
            switch (g)
            {
                case "발라드":
                    for (int i = 0; i < 8; i++) C(i * 0.5, 0.5, 0.55f, up[i % up.Length == 0 ? 0 : i % up.Length] + (i == 4 ? 12 : 0));
                    C(0, 4, 0.35f, ch);
                    B(0, 2, bassNote, 0.7f); B(2, 2, bassNote + (r.Next(3) == 0 ? 7 : 0), 0.65f);
                    if (drumsOn) { D(0, 36, 0.7f); D(2, 38, 0.5f); D(2.5, 36, 0.4f); for (int i = 0; i < 4; i++) D(i, 42, 0.25f); }
                    break;
                case "댄스팝":
                    for (int i = 0; i < 4; i++) C(i + 0.5, 0.35, 0.6f, up);
                    for (int i = 0; i < 8; i++) B(i * 0.5, 0.4, bassNote + (i % 2 == 1 ? 12 : 0), 0.8f);
                    if (drumsOn) { for (int i = 0; i < 4; i++) { D(i, 36, 0.95f); D(i + 0.5, 42, 0.5f); } D(1, 39, 0.8f); D(3, 39, 0.8f); D(1, 38, 0.5f); D(3, 38, 0.5f); }
                    break;
                case "트로트":
                    for (int i = 0; i < 4; i++) { B(i, 0.45, i % 2 == 0 ? bassNote : bassNote + 7, 0.9f); C(i + 0.5, 0.35, 0.6f, up); }
                    if (drumsOn) { for (int i = 0; i < 4; i++) { D(i, 36, i % 2 == 0 ? 0.9f : 0.6f); D(i + 0.5, 38, 0.55f); D(i + 0.5, 42, 0.4f); } }
                    break;
                case "힙합":
                    C(0, 4, 0.5f, ch.Select(n => n + 12).ToArray());
                    B(0, 0.75, bassNote, 0.9f); B(1.75, 0.5, bassNote, 0.7f); B(2.5, 1.2, bassNote, 0.85f);
                    if (drumsOn) { D(0, 36, 0.95f); D(1.75, 36, 0.7f); D(2.5, 36, 0.85f); D(1, 38, 0.9f); D(3, 38, 0.9f); for (int i = 0; i < 8; i++) D(i * 0.5 + (i % 2 == 1 ? 0.08 : 0), 42, i % 2 == 0 ? 0.45f : 0.3f); }
                    break;
                case "록":
                    for (int i = 0; i < 8; i++) C(i * 0.5, 0.45, 0.7f, ch[0], ch[0] + 7, ch[0] + 12);
                    for (int i = 0; i < 8; i++) B(i * 0.5, 0.45, bassNote, 0.85f);
                    if (drumsOn) { D(0, 36, 0.95f); D(1.5, 36, 0.7f); D(2, 36, 0.9f); D(1, 38, 0.95f); D(3, 38, 0.95f); for (int i = 0; i < 8; i++) D(i * 0.5, 42, 0.45f); if (b == 0) D(0, 49, 0.6f); }
                    break;
                case "어쿠스틱":
                    { double[] st = { 0, 1, 1.5, 2.5, 3, 3.5 }; foreach (var x in st) C(x, 0.9, x % 1 == 0 ? 0.65f : 0.45f, up); }
                    B(0, 2, bassNote, 0.6f); B(2, 2, bassNote + 7 > 47 ? bassNote - 5 : bassNote + 7, 0.55f);
                    if (drumsOn) { D(0, 36, 0.6f); D(2, 36, 0.5f); D(1, 37, 0.5f); D(3, 37, 0.5f); }
                    break;
                case "시티팝":
                    C(0, 1.4, 0.55f, up); C(1.5, 0.4, 0.45f, up); C(2.5, 1.4, 0.5f, up);
                    { double[] bp = { 0, 0.75, 1.5, 2, 2.75, 3.5 }; int[] off = { 0, 12, 7, 0, 12, 10 }; for (int i = 0; i < bp.Length; i++) B(bp[i], 0.3, bassNote + off[i], 0.8f); }
                    if (drumsOn) { D(0, 36, 0.85f); D(2.5, 36, 0.7f); D(1, 38, 0.8f); D(3, 38, 0.8f); for (int i = 0; i < 16; i++) D(i * 0.25, 42, i % 2 == 0 ? 0.35f : 0.2f); }
                    break;
                default: // R&B
                    C(0, 4, 0.45f, up);
                    B(0, 1.5, bassNote, 0.8f); B(1.5, 0.5, bassNote + 12, 0.5f); B(2.5, 1.5, bassNote + 7 > 47 ? bassNote - 5 : bassNote + 7, 0.7f);
                    if (drumsOn) { D(0, 36, 0.85f); D(2.75, 36, 0.6f); D(1, 39, 0.7f); D(3, 39, 0.7f); for (int i = 0; i < 8; i++) D(i * 0.5, 42, 0.3f); D(3.75, 42, 0.25f); }
                    break;
            }
        }

        // ───────── 멜로디 ─────────
        static readonly int[][] RhythmBank =
        {
            new[] { 1, 0, 1, 1, 0, 1, 1, 0 }, new[] { 1, 1, 1, 0, 1, 1, 0, 0 }, new[] { 0, 1, 1, 1, 1, 0, 1, 0 },
            new[] { 1, 0, 1, 0, 1, 1, 1, 0 }, new[] { 1, 1, 0, 1, 1, 0, 1, 0 },
        };
        static readonly int[][] RhythmLong = { new[] { 1, 0, 0, 1, 0, 1, 0, 0 }, new[] { 1, 0, 1, 0, 1, 0, 0, 0 }, new[] { 0, 1, 0, 1, 1, 0, 0, 0 }, new[] { 1, 0, 0, 0, 1, 0, 1, 0 } };

        static void MakeMelody(Song s, Random r)
        {
            var sc = s.Minor ? Dsp.Minor : Dsp.Major;
            // 음역: 내 녹음 음역 > 남/여 기본
            double lo = s.Idea.LowMidi > 0 ? s.Idea.LowMidi : (s.Idea.Voice == "여자" ? 57 : 48);
            double hi = s.Idea.HighMidi > lo + 7 ? s.Idea.HighMidi : lo + 17;
            var pool = new List<int>();
            for (int m = (int)lo; m <= (int)hi; m++) if (Array.IndexOf(sc, ((m - s.Key) % 12 + 12) % 12) >= 0) pool.Add(m);
            if (pool.Count < 5) for (int m = 48; m <= 67; m++) if (Array.IndexOf(sc, ((m - s.Key) % 12 + 12) % 12) >= 0) pool.Add(m);
            int prev = pool[pool.Count / 3];
            foreach (var sec in s.Sections)
            {
                if (sec.Name == "인트로" || sec.Name == "간주" || sec.Name == "아웃트로") continue;
                bool chorus = sec.Name.Contains("후렴");
                // 음역 안에서 후렴은 위쪽, 절은 아래쪽
                int lowI = chorus ? pool.Count / 3 : 0, highI = chorus ? pool.Count - 1 : Math.Max(4, pool.Count * 2 / 3);
                if (sec.Lines != null && sec.Lines.Length > 0)
                {
                    // 가사 한 줄 = 2마디(8분음표 16칸)
                    for (int li = 0; li < sec.Lines.Length; li++)
                    {
                        var syl = Syllables(sec.Lines[li]); int n = syl.Count; if (n == 0) continue;
                        double start = (sec.StartBar + li * 2) * 4.0; if (start >= (sec.StartBar + sec.Bars) * 4) break;
                        double unit = n > 14 ? 0.25 : 0.5; int slots = (int)(8 / unit) - (unit == 0.5 ? 2 : 4);
                        var pos = new List<int>();
                        if (n >= slots) for (int k = 0; k < n; k++) pos.Add(k * slots / n);
                        else { int lead = r.Next(0, Math.Max(1, Math.Min(2, slots - n))); for (int k = 0; k < n; k++) pos.Add(lead + (int)Math.Round(k * (slots - lead - 1) / (double)Math.Max(1, n - 1))); }
                        pos = pos.Distinct().ToList(); while (pos.Count < n) pos.Add(pos[pos.Count - 1] + 1);
                        for (int k = 0; k < n; k++)
                        {
                            double beat = start + pos[k] * unit;
                            double next = k + 1 < n ? start + pos[k + 1] * unit : start + 7.5;
                            int barIdx = (int)(beat / 4) - sec.StartBar; string chord = sec.Chords[Math.Min(sec.Chords.Length - 1, Math.Max(0, barIdx))];
                            bool strong = Math.Abs(beat % 1) < 1e-6; bool end = k == n - 1;
                            prev = PickNote(pool, prev, chord, strong || end, end, lowI, highI, r, li % 2 == 1 && end);
                            s.Melody.Add(new Note { Beat = beat, Len = Math.Max(unit * 0.9, next - beat - 0.05), Midi = prev, Vel = 0.8f, Syl = syl[k] });
                        }
                    }
                }
                else
                {
                    // 4마디 한 단락: A A' B A'' 리듬
                    for (int ph = 0; ph < sec.Bars; ph += 4)
                    {
                        var bank = chorus ? RhythmLong : RhythmBank;
                        int[] ra = bank[r.Next(bank.Length)], rb = bank[r.Next(bank.Length)];
                        for (int b = 0; b < 4 && ph + b < sec.Bars; b++)
                        {
                            int[] rh = b == 2 ? rb : ra; bool phraseEnd = b == 3;
                            var on = new List<int>(); for (int i = 0; i < 8; i++) if (rh[i] == 1) on.Add(i);
                            if (phraseEnd) on = on.Where(i => i < 5).ToList();
                            if (on.Count == 0) on.Add(0);
                            string chord = sec.Chords[ph + b];
                            for (int k = 0; k < on.Count; k++)
                            {
                                double beat = (sec.StartBar + ph + b) * 4 + on[k] * 0.5;
                                double next = k + 1 < on.Count ? (sec.StartBar + ph + b) * 4 + on[k + 1] * 0.5 : (sec.StartBar + ph + b + 1) * 4;
                                bool strong = on[k] % 2 == 0; bool end = phraseEnd && k == on.Count - 1;
                                prev = PickNote(pool, prev, chord, strong, end, lowI, highI, r, ph % 8 == 0 && end);
                                s.Melody.Add(new Note { Beat = beat, Len = Math.Max(0.3, next - beat - (end ? 0.5 : 0.05)), Midi = prev, Vel = strong ? 0.85f : 0.7f });
                            }
                        }
                    }
                }
            }
        }

        static int PickNote(List<int> pool, int prev, string chord, bool strong, bool end, int lowI, int highI, Random r, bool openEnd)
        {
            var ct = ParseChord(chord); var pcs = ct?.Select(n => n % 12).ToArray() ?? new int[0];
            int pi = pool.IndexOf(prev); if (pi < 0) pi = pool.Count / 2;
            var cands = new List<(int idx, double score)>();
            for (int i = Math.Max(0, lowI); i <= Math.Min(pool.Count - 1, highI); i++)
            {
                int m = pool[i]; double d = Math.Abs(i - pi), sc = -d * 1.1;
                bool isCt = pcs.Contains(m % 12);
                if (strong && isCt) sc += 2.5; if (!strong && d == 1) sc += 1.2;
                if (d == 0) sc -= strong ? 0.3 : 1.0; if (d > 4) sc -= 3;
                if (end && pcs.Length > 0 && m % 12 == pcs[0]) sc += openEnd ? 0.5 : 2.5;
                if (end && openEnd && pcs.Length > 1 && m % 12 == pcs[1]) sc += 2;
                sc += r.NextDouble() * 1.6;
                cands.Add((i, sc));
            }
            return pool[cands.OrderByDescending(c => c.score).First().idx];
        }

        // ───────── 소리 만들기 ─────────
        public static float[] Render(Song s, bool backing = true, bool guide = true, double guideVol = 0.7)
        {
            double spb = s.SecPerBeat; int n = (int)((s.TotalBars * 4 + 2) * spb * Wav.SR);
            var y = new float[n];
            if (backing)
            {
                foreach (var nt in s.Chords) AddNote(y, nt, spb, s.Genre switch { "록" => "power", "어쿠스틱" => "guitar", "시티팝" => "ep", "R&B" => "ep", "힙합" => "pad", _ => "piano" }, 0.16);
                foreach (var nt in s.Bass) AddNote(y, nt, spb, "bass", 0.38);
                var kit = new Dictionary<int, float[]>();
                foreach (var nt in s.Drums)
                {
                    if (!kit.TryGetValue(nt.Midi, out var smp)) kit[nt.Midi] = smp = Drum(nt.Midi);
                    int st = (int)(nt.Beat * spb * Wav.SR);
                    for (int i = 0; i < smp.Length && st + i < n; i++) y[st + i] += smp[i] * nt.Vel * 0.55f;
                }
            }
            if (guide) foreach (var nt in s.Melody) AddNote(y, nt, spb, "lead", 0.3 * guideVol);
            var rv = Dsp.Reverb(y, 0.55, 0.5, 0.18);
            for (int i = 0; i < n; i++) rv[i] = (float)Math.Tanh(rv[i] * 1.1);
            return Dsp.Normalize(rv, -1.5);
        }

        static void AddNote(float[] y, Note nt, double spb, string inst, double vol)
        {
            int st = (int)(nt.Beat * spb * Wav.SR); double dur = nt.Len * spb; double f = Dsp.Hz(nt.Midi);
            double rel = inst == "pad" ? 0.4 : inst == "guitar" ? 0.6 : 0.12;
            int len = (int)((dur + rel) * Wav.SR); var rnd = new Random(nt.Midi * 31 + st);
            float[] ks = null; int kp = 0, kl = 0;
            if (inst == "guitar") { kl = (int)(Wav.SR / f); ks = new float[kl]; for (int i = 0; i < kl; i++) ks[i] = (float)(rnd.NextDouble() * 2 - 1); len = (int)(Math.Max(dur, 1.2) * Wav.SR); }
            double lp = 0, ph = 0;
            for (int i = 0; i < len && st + i < y.Length; i++)
            {
                if (st + i < 0) continue;
                double t = i / (double)Wav.SR, v;
                double env = t < dur ? 1 : Math.Max(0, 1 - (t - dur) / rel);
                switch (inst)
                {
                    case "piano":
                        v = 0; for (int h = 1; h <= 6; h++) v += Math.Sin(2 * Math.PI * f * h * t * (1 + 0.0004 * h)) * Math.Exp(-t * (1.2 + h * 0.9)) / h;
                        env *= Math.Min(1, t * 400); break;
                    case "ep":
                        { double mod = Math.Sin(2 * Math.PI * f * t) * 1.8 * Math.Exp(-t * 4); v = Math.Sin(2 * Math.PI * f * t + mod) * Math.Exp(-t * 1.1); env *= Math.Min(1, t * 300); }
                        break;
                    case "pad":
                        v = 0; for (int d = -1; d <= 1; d++) v += Saw(f * (1 + d * 0.004) * t);
                        lp += (v / 3 - lp) * 0.04; v = lp * 1.6; env *= Math.Min(1, t / 0.25); break;
                    case "power":
                        v = Saw(f * t) + Saw(f * 1.003 * t) * 0.7; lp += (v - lp) * 0.25; v = Math.Tanh(lp * 2.5) * 0.6; env *= Math.Min(1, t * 200); break;
                    case "guitar":
                        { int a = kp, b = (kp + 1) % kl; float o = ks[a]; ks[a] = 0.4985f * (ks[a] + ks[b]); kp = b; v = o * 0.9; }
                        break;
                    case "bass":
                        v = Math.Sin(2 * Math.PI * f * t) + 0.35 * Saw(f * t); lp += (v - lp) * 0.08; v = lp * 1.3; env *= Math.Min(1, t * 300) * (0.6 + 0.4 * Math.Exp(-t * 3)); break;
                    default: // lead: 부드러운 피리 소리 + 늦게 들어오는 떨림
                        { double vib = t > 0.18 ? Math.Sin(2 * Math.PI * 5.2 * t) * 0.006 * Math.Min(1, (t - 0.18) * 4) : 0; ph += 2 * Math.PI * f * (1 + vib) / Wav.SR; v = Math.Sin(ph) + 0.18 * Math.Sin(3 * ph) + 0.08 * Math.Sin(2 * ph); env *= Math.Min(1, t / 0.03); }
                        break;
                }
                y[st + i] += (float)(v * env * vol * nt.Vel);
            }
        }

        static double Saw(double phase) { double p = phase - Math.Floor(phase); return 2 * p - 1; }

        static float[] Drum(int m)
        {
            var rnd = new Random(m); int n = (int)(Wav.SR * (m == 49 ? 1.2 : m == 36 ? 0.35 : 0.25)); var y = new float[n];
            double ph = 0; var hp = Biquad.HighPass(m == 42 ? 7000 : m == 49 ? 5000 : 1500, 0.7); var bp = Biquad.Peak(200, 1, 6);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)Wav.SR, nz = rnd.NextDouble() * 2 - 1, v;
                switch (m)
                {
                    case 36: { double f = 45 + 110 * Math.Exp(-t * 30); ph += 2 * Math.PI * f / Wav.SR; v = Math.Sin(ph) * Math.Exp(-t * 9) * 1.4; } break;
                    case 38: v = (hp.Run((float)nz) * 0.8 + Math.Sin(2 * Math.PI * 185 * t) * 0.5) * Math.Exp(-t * 18); break;
                    case 39: { double e = Math.Exp(-(t % 0.012) * 300) * (t < 0.036 ? 1 : 0) + (t >= 0.036 ? Math.Exp(-(t - 0.036) * 25) : 0); v = hp.Run((float)nz) * e * 0.9; } break;
                    case 37: v = (Math.Sin(2 * Math.PI * 900 * t) * 0.3 + hp.Run((float)nz) * 0.5) * Math.Exp(-t * 35); break;
                    case 49: v = hp.Run((float)nz) * Math.Exp(-t * 3) * 0.5; break;
                    default: v = hp.Run((float)nz) * Math.Exp(-t * (m == 46 ? 12 : 60)) * 0.6; break;
                }
                y[i] = (float)v;
            }
            return y;
        }

        /// <summary>박자 세기 소리(메트로놈). 첫 박은 높은 소리</summary>
        public static float[] Metronome(int bpm, int bars)
        {
            double spb = 60.0 / bpm; int n = (int)(bars * 4 * spb * Wav.SR); var y = new float[n];
            for (int b = 0; b < bars * 4; b++)
            {
                int st = (int)(b * spb * Wav.SR); double f = b % 4 == 0 ? 1600 : 1000;
                for (int i = 0; i < 2200 && st + i < n; i++) y[st + i] += (float)(Math.Sin(2 * Math.PI * f * i / Wav.SR) * Math.Exp(-i / 300.0) * 0.6);
            }
            return y;
        }

        // ───────── MIDI 저장 ─────────
        public static void SaveMidi(Song s, string path)
        {
            const int PPQ = 480;
            var tracks = new List<byte[]>();
            var t0 = new List<byte>(); int tempo = 60000000 / s.Bpm;
            t0.AddRange(new byte[] { 0, 0xFF, 0x51, 3, (byte)(tempo >> 16), (byte)(tempo >> 8), (byte)tempo });
            t0.AddRange(new byte[] { 0, 0xFF, 0x58, 4, 4, 2, 24, 8 });
            t0.AddRange(new byte[] { 0, 0xFF, 0x2F, 0 }); tracks.Add(t0.ToArray());
            int chordProg = s.Genre switch { "록" => 30, "어쿠스틱" => 25, "시티팝" => 4, "R&B" => 4, "힙합" => 89, _ => 0 };
            tracks.Add(Track("멜로디", s.Melody, 0, 73, PPQ, true));
            tracks.Add(Track("화음", s.Chords, 1, chordProg, PPQ, false));
            tracks.Add(Track("베이스", s.Bass, 2, 33, PPQ, false));
            tracks.Add(Track("드럼", s.Drums, 9, -1, PPQ, false));
            using (var fs = File.Create(path))
            {
                var w = new BinaryWriter(fs);
                w.Write(Encoding.ASCII.GetBytes("MThd")); W32(w, 6); W16(w, 1); W16(w, tracks.Count); W16(w, PPQ);
                foreach (var t in tracks) { w.Write(Encoding.ASCII.GetBytes("MTrk")); W32(w, t.Length); w.Write(t); }
            }
        }

        static byte[] Track(string name, List<Note> notes, int ch, int prog, int ppq, bool lyrics)
        {
            var ev = new List<(long tick, int order, byte[] data)>();
            var nb = Encoding.UTF8.GetBytes(name);
            ev.Add((0, 0, new byte[] { 0xFF, 0x03 }.Concat(VarLen(nb.Length)).Concat(nb).ToArray()));
            if (prog >= 0) ev.Add((0, 1, new byte[] { (byte)(0xC0 | ch), (byte)prog }));
            foreach (var n in notes)
            {
                long on = (long)Math.Round(n.Beat * ppq), off = (long)Math.Round((n.Beat + n.Len) * ppq);
                if (lyrics && n.Syl != null) { var lb = Encoding.UTF8.GetBytes(n.Syl); ev.Add((on, 2, new byte[] { 0xFF, 0x05 }.Concat(VarLen(lb.Length)).Concat(lb).ToArray())); }
                ev.Add((on, 3, new byte[] { (byte)(0x90 | ch), (byte)Math.Max(0, Math.Min(127, n.Midi)), (byte)Math.Max(1, Math.Min(127, (int)(n.Vel * 110))) }));
                ev.Add((Math.Max(on + 1, off), 1, new byte[] { (byte)(0x80 | ch), (byte)Math.Max(0, Math.Min(127, n.Midi)), 0 }));
            }
            var outb = new List<byte>(); long last = 0;
            foreach (var e in ev.OrderBy(e => e.tick).ThenBy(e => e.order)) { outb.AddRange(VarLen((int)(e.tick - last))); outb.AddRange(e.data); last = e.tick; }
            outb.AddRange(new byte[] { 0, 0xFF, 0x2F, 0 });
            return outb.ToArray();
        }

        static IEnumerable<byte> VarLen(int v)
        {
            var b = new List<byte> { (byte)(v & 0x7F) }; v >>= 7;
            while (v > 0) { b.Insert(0, (byte)((v & 0x7F) | 0x80)); v >>= 7; }
            return b;
        }
        static void W32(BinaryWriter w, int v) { w.Write((byte)(v >> 24)); w.Write((byte)(v >> 16)); w.Write((byte)(v >> 8)); w.Write((byte)v); }
        static void W16(BinaryWriter w, int v) { w.Write((byte)(v >> 8)); w.Write((byte)v); }

        /// <summary>아이디어 문장에서 장르·분위기·빠르기 짐작</summary>
        public static void ReadIdeaText(string text, SongIdea idea, List<string> notes)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            string t = text.ToLower();
            var gmap = new (string[] k, string g)[] {
                (new[]{"발라드","이별","그리움","ballad"}, "발라드"), (new[]{"댄스","클럽","아이돌","dance","edm"}, "댄스팝"), (new[]{"트로트","뽕짝","효도","어머니","고향"}, "트로트"),
                (new[]{"힙합","랩","rap","hiphop","붐뱁"}, "힙합"), (new[]{"록","락","밴드","rock","기타 지르"}, "록"), (new[]{"어쿠스틱","통기타","캠핑","acoustic","포크"}, "어쿠스틱"),
                (new[]{"시티팝","드라이브","도시","밤거리","city"}, "시티팝"), (new[]{"알앤비","r&b","rnb","그루브","소울"}, "R&B") };
            var mmap = new (string[] k, string m)[] {
                (new[]{"밝","행복","희망","응원","햇살","봄"}, "밝음"), (new[]{"설레","사랑","고백","첫","두근"}, "설렘"), (new[]{"잔잔","조용","새벽","편안","카페","위로"}, "잔잔"),
                (new[]{"슬프","이별","눈물","비","그리","외로","가을"}, "슬픔"), (new[]{"신나","파티","여름","축제","달리","운동"}, "신남"), (new[]{"웅장","영화","전쟁","영웅","결의","도전"}, "웅장") };
            foreach (var (k, g) in gmap) if (k.Any(w => t.Contains(w))) { idea.Genre = g; notes.Add($"'{k.First(w => t.Contains(w))}' → 장르 {g}"); break; }
            foreach (var (k, m) in mmap) if (k.Any(w => t.Contains(w))) { idea.Mood = m; notes.Add($"'{k.First(w => t.Contains(w))}' → 분위기 {m}"); break; }
            if (t.Contains("빠르") || t.Contains("빠른")) { idea.Bpm = DefaultBpm(idea.Genre, idea.Mood, new Random(1)) + 15; notes.Add("'빠르게' → 빠르기 올림"); }
            if (t.Contains("느리") || t.Contains("느린")) { idea.Bpm = DefaultBpm(idea.Genre, idea.Mood, new Random(1)) - 12; notes.Add("'느리게' → 빠르기 내림"); }
            if (t.Contains("여자") || t.Contains("여성")) { idea.Voice = "여자"; notes.Add("'여자' → 여자 음역"); }
            if (t.Contains("남자") || t.Contains("남성")) { idea.Voice = "남자"; notes.Add("'남자' → 남자 음역"); }
        }
    }
}
