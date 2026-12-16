using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Dandi
{
    /// <summary>창 없이 기능 시험: DandiSong.exe --selftest 결과.txt</summary>
    static class SelfTest
    {
        const int SR = Wav.SR;

        /// <summary>가짜 노래: 도레미 멜로디를 일부러 음정(±20~45센트)·박자(±50ms) 틀리게, 떨림 포함 '아~' 소리로</summary>
        public static float[] FakeVoice(out double[] truthMidi, double seconds, int seed = 3, double bpm = 100)
        {
            var r = new Random(seed); int n = (int)(seconds * SR); var y = new float[n];
            truthMidi = new double[n / PitchTrack.Hop + 1];
            int[] mel = { 60, 62, 64, 65, 67, 65, 64, 62, 60, 64, 67, 72, 71, 69, 67, 65 };
            double beat = 60.0 / bpm; double ph = 0;
            for (int k = 0; ; k++)
            {
                double t0 = 0.3 + k * beat + (k == 0 ? 0 : (r.NextDouble() * 2 - 1) * 0.05), dur = beat * 0.88;
                if (t0 + dur > seconds - 0.1) break;
                double baseMidi = mel[k % mel.Length] + (r.Next(2) == 0 ? -1 : 1) * (0.2 + r.NextDouble() * 0.25);
                int a = (int)(t0 * SR), b = (int)((t0 + dur) * SR);
                for (int i = a; i < b && i < n; i++)
                {
                    double t = (i - a) / (double)SR;
                    double vib = t > 0.25 ? 0.25 * Math.Sin(2 * Math.PI * 5.5 * t) * Math.Min(1, (t - 0.25) * 5) : 0;
                    double m = baseMidi + vib, f = Dsp.Hz(m);
                    ph += 2 * Math.PI * f / SR;
                    double v = 0; for (int h = 1; h * f < 5000; h++) v += Math.Sin(h * ph) / Math.Pow(h, 1.1);
                    double env = Math.Min(1, t / 0.03) * Math.Min(1, (dur - t) / 0.04);
                    y[i] = (float)(v * env * 0.18);
                    if (i % PitchTrack.Hop == 0) truthMidi[i / PitchTrack.Hop] = m;
                }
            }
            // '아' 모음 모양(포먼트)과 약한 잡음
            foreach (var bq in new[] { Biquad.Peak(700, 2.5, 12), Biquad.Peak(1220, 3, 9), Biquad.Peak(2600, 4, 7), Biquad.LowPass(6000, 0.7) })
                for (int i = 0; i < n; i++) y[i] = bq.Run(y[i]);
            for (int i = 0; i < n; i++) y[i] += (float)((r.NextDouble() * 2 - 1) * 0.002);
            return Dsp.Normalize(y, -3);
        }

        static double CharMatch(string want, string got)
        {
            var a = want.Where(c => c >= 0xAC00 && c <= 0xD7A3).ToArray(); var b = got.Where(c => c >= 0xAC00 && c <= 0xD7A3).ToArray();
            if (a.Length == 0) return 0; var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i; for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return Math.Max(0, 1 - d[a.Length, b.Length] / (double)a.Length);
        }

        /// <summary>사람 목소리 가이드: 실제로 Qwen으로 만들고, 음 높이와 받아쓰기(faster-whisper)로 가사가 맞게 들리는지 확인</summary>
        /// <summary>화면 점검·자체 시험용 가짜 클로드 답(양식 확인)</summary>
        public const string SampleReview = "[점수]\n요즘흐름=6\n가사=7\n작곡편곡=6\n녹음믹스=5\n완성도=6\n[먼저 고칠 3가지]\n- 첫 후렴이 늦어요. 1절을 4마디 줄여 30초 안에 후렴이 나오게 {작곡}\n- 후렴 첫 줄을 더 짧고 귀에 남게 {작사:5}\n- 음정이 평균 28센트 어긋나요. 음정 살짝 맞추기 {편집:음정}\n[① 요즘 흐름과 맞나]\n- 곡 길이 2분 40초는 요즘 흐름에 맞아요\n[② 작사가 눈으로 고칠 곳]\n- '별을 세어 보네'는 뻔해요. 예: '창문에 네 이름을 그려' {작사:2}\n[③ 작곡가·편곡가 눈으로 고칠 곳]\n- 후렴 멜로디가 1절보다 높지 않아요 {작곡}\n[④ 음원으로 낸다면 녹음·믹스]\n- 크기가 -20 LUFS로 작아요. 소리 크기 맞추기 {편집:크기}\n- 쉬는 곳 잡음이 커요 {편집:잡음}\n[⑤ 넣으면 좋은 것]\n- 후렴 뒤에 짧은 '우-' 코러스\n[한 줄 총평]\n- 따뜻한 첫 곡, 후렴만 당기면 좋아요";

        /// <summary>클로드 점검 실제 시험: 가짜 가사·작곡·녹음으로 클로드를 불러 결과와 시간을 기록</summary>
        public static int ReviewTest(string outPath, bool web)
        {
            var sb = new StringBuilder();
            try
            {
                string lyr = "[1절]\n조용한 밤 작은 골목에 서서\n너를 기다려 별을 세어 보네\n바람이 불어 네 이름 부르면\n가로등 아래 그림자 하나\n[후렴]\n사랑해 오늘도 내일도\n우리 함께 걸어가요\n사랑해 오늘도 내일도\n우리 함께 걸어가요";
                var s = Composer.Compose(new SongIdea { Genre = "발라드", Mood = "설렘", Lyrics = lyr, Seed = 1, Voice = "여자", Length = "짧게(약 1분)" });
                var v = FakeVoice(out _, 30, 5, s.Bpm); var pt = Dsp.Yin(v); var a = Dsp.Analyze(v, pt);
                var facts = SongReview.Facts(lyr, s, v, a);
                sb.AppendLine("=== 보낸 숫자 ===").AppendLine(facts).AppendLine();
                var sw = Stopwatch.StartNew(); var ans = SongReview.Ask(facts, web, "후렴이 약한지").GetAwaiter().GetResult(); sw.Stop();
                var r = SongReview.Parse(ans);
                sb.AppendLine($"=== 클로드 답 ({sw.Elapsed.TotalSeconds:0}초, 웹 검색 {(web ? "켬" : "끔")}) ===").AppendLine(ans).AppendLine();
                sb.AppendLine("=== 읽어 낸 결과 ===").AppendLine(SongReview.Pretty(r));
                int go = r.Top.Concat(r.Parts.SelectMany(p => p.Items)).Count(i => i.Go != null);
                bool ok = r.Scores.Count >= 5 && r.Top.Count >= 3 && r.Parts.Count >= 5 && go >= 3;
                sb.AppendLine().AppendLine($"점수 {r.Scores.Count}개 · 먼저 고칠 것 {r.Top.Count}개 · 칸 {r.Parts.Count}개 · 바로 가기 {go}개 → {(ok ? "통과" : "실패")}");
                File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true)); return ok ? 0 : 1;
            }
            catch (Exception ex) { sb.AppendLine("오류: " + ex); File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true)); return 2; }
        }

        /// <summary>AI 가수(ACE-Step 0.6B) 가이드 실제 시험: 작곡 → AI 가수 노래 → 시간·길이 기록, 소리 파일 저장</summary>
        public static int AceTest(string outPath, string voice)
        {
            var sb = new StringBuilder(); var dir = Path.GetDirectoryName(Path.GetFullPath(outPath)); bool female = voice != "male";
            try
            {
                string lyr = "[1절]\n오늘도 창문 너머로\n햇살이 내게 말을 걸어\n천천히 걸어도 괜찮아\n네 곁에 내가 있을게\n[후렴]\n괜찮아 괜찮아 우리\n조금 늦어도 괜찮아\n손을 잡고 걸어가면\n내일은 더 빛날 거야";
                var s = Composer.Compose(new SongIdea { Genre = "발라드", Mood = "잔잔", Lyrics = lyr, Seed = 1, Voice = female ? "여자" : "남자", Length = "짧게(약 1분)" });
                string ly = AceSinger.LyricsText(s, out int lines, out int syl);
                sb.AppendLine($"작곡: {s.Summary}").AppendLine($"AI 가수에게 준 것: 빠르기 {s.Bpm} · 조 {AceSinger.KeyText(s)} · 길이 {AceSinger.Duration(s, lines, syl)}초 (가사 {lines}줄·{syl}글자)").AppendLine("설명: " + AceSinger.Caption(s, female)).AppendLine(ly).AppendLine();
                var sw = Stopwatch.StartNew(); var y = AceSinger.Sing(s, female, m => { }, out string sum); sw.Stop();
                var wp = Path.Combine(dir, "AI가수_" + voice + ".wav"); Wav.Write(wp, y);
                sb.AppendLine($"{sum} · 앱에서 잰 시간 {sw.Elapsed.TotalSeconds:0}초 · 소리 길이 {y.Length / (double)SR:0.0}초 → {wp}");
                var sw2 = Stopwatch.StartNew(); AceSinger.Sing(s, female, null, out string sum2); sw2.Stop();
                sb.AppendLine($"같은 가사 다시: {sum2} · {sw2.Elapsed.TotalSeconds:0.0}초");
                File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true)); return y.Length > SR * 10 ? 0 : 1;
            }
            catch (Exception ex) { sb.AppendLine("실패: " + ex.Message + "\n" + ex.StackTrace); File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true)); return 2; }
        }

        public static int HumanTest(string outPath, string voice)
        {
            var sb = new StringBuilder(); var dir = Path.GetDirectoryName(Path.GetFullPath(outPath)); bool female = voice != "male";
            try
            {
                string lyr = "[1절]\n조용한 밤 작은 골목에 서서\n너를 기다려 별을 세어 보네\n[후렴]\n사랑해 오늘도 내일도\n우리 함께 걸어가요";
                var s = Composer.Compose(new SongIdea { Genre = "발라드", Mood = "설렘", Lyrics = lyr, Seed = 1, Voice = female ? "여자" : "남자", Length = "짧게(약 1분)" });
                var sw = Stopwatch.StartNew(); string sum = "기계 목소리"; var y = voice == "machine" ? Singer.Sing(s) : HumanSinger.Sing(s, female, m => sb.AppendLine("  " + m), out sum); sw.Stop();
                var wp = Path.Combine(dir, "사람가이드_" + voice + ".wav"); Wav.Write(wp, y);
                Wav.Write(Path.Combine(dir, "사람가이드_반주섞음_" + (female ? "여자" : "남자") + ".wav"), Dsp.Normalize(Dsp.Mix(y, 1.0, Composer.Render(s, true, false), 0.6), -1));
                sb.AppendLine($"{sum}, {sw.Elapsed.TotalSeconds:0.0}초 → {wp}");
                // 음 높이
                var pt = Dsp.Yin(y); double spb = s.SecPerBeat; int hit = 0, tot = 0; var lines = Singer.LyricLines(s);
                foreach (var n in lines.SelectMany(l => l.Ns).Where(m => m.Len * spb > 0.3))
                {
                    var fs = new List<double>(); int a = (int)((n.Beat * spb + 0.1) * SR / PitchTrack.Hop), b = (int)(((n.Beat + n.Len) * spb - 0.08) * SR / PitchTrack.Hop);
                    for (int f = a; f < b && f < pt.F0.Length; f++) if (pt.F0[f] > 0) fs.Add(Dsp.Midi(pt.F0[f]));
                    if (fs.Count < 3) continue; tot++; fs.Sort(); double m = fs[fs.Count / 2], want = n.Midi + (female && s.Idea.Voice != "여자" ? 12 : 0);
                    if (Math.Abs(m - want) < 0.6) hit++; else sb.AppendLine($"    빗나감 {n.Syl} {n.Beat * spb:0.00}초 원함 {want} 들림 {m:0.0} (잡힌 칸 {fs.Count})");
                }
                sb.AppendLine($"음 높이: 음 {tot}개 중 {hit}개 맞음 ({(tot > 0 ? hit * 100 / tot : 0)}%)");
                // 받아쓰기: 줄마다 잘라서
                var files = new List<string>();
                for (int i = 0; i < lines.Count; i++)
                {
                    int a = (int)(Math.Max(0, lines[i].T0 - 0.1) * SR), b = Math.Min(y.Length, (int)((lines[i].T1 + 0.4) * SR));
                    var seg = new float[Math.Max(1, b - a)]; Array.Copy(y, a, seg, 0, seg.Length);
                    var f = Path.Combine(dir, $"줄{i + 1}.wav"); Wav.Write(f, seg); files.Add(f);
                }
                foreach (var L in lines.Take(voice == "machine" ? 0 : 2))
                {
                    var sp = HumanSinger.Speak(new[] { L.Text }, female ? "Sohee" : "Dylan", null)[L.Text]; var bd = HumanSinger.Syllabify(sp.X, sp.Words, L.Ns.Count);
                    sb.AppendLine("  경계 '" + L.Text + "': " + string.Join(" ", bd.Select(v => (v / (double)SR).ToString("0.00"))) + "  단어 " + string.Join(" ", sp.Words.Select(w => $"{w.w}[{w.s:0.00}-{w.e:0.00}]")));
                    Wav.Write(Path.Combine(dir, "읽기_" + lines.IndexOf(L) + ".wav"), sp.X);
                }
                var heard = HumanSinger.Transcribe(files); double sumM = 0;
                for (int i = 0; i < lines.Count; i++) { double m = CharMatch(lines[i].Text, heard[i]); sumM += m; sb.AppendLine($"  {i + 1}. 가사 '{lines[i].Text}' → 들림 '{heard[i]}'  ({m * 100:0}%)"); }
                double avg = sumM / Math.Max(1, lines.Count);
                sb.AppendLine($"받아쓰기 글자 맞음 평균 {avg * 100:0}%");
                File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
                return avg >= 0.6 && tot > 0 && hit >= tot * 0.8 ? 0 : 1;
            }
            catch (Exception ex) { sb.AppendLine("실패: " + ex.Message + "\n" + ex.StackTrace); File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true)); return 2; }
        }

        public static int Run(string outPath)
        {
            var sb = new StringBuilder(); int fail = 0, pass = 0;
            void Check(string name, bool ok, string detail) { sb.AppendLine((ok ? "통과 " : "실패 ") + name + " — " + detail); if (ok) pass++; else fail++; }
            void Try(string name, Action a) { try { a(); } catch (Exception ex) { Check(name, false, "오류: " + ex.GetType().Name + " " + ex.Message); } }
            var sw = Stopwatch.StartNew();
            sb.AppendLine("단디 노래만들기 v" + Program.Version + " 자체 시험  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            var tmp = Path.Combine(Path.GetTempPath(), "DandiSong_test"); Directory.CreateDirectory(tmp);

            var x = FakeVoice(out var truth, 12);
            Wav.Write(Path.Combine(tmp, "가짜노래_원본.wav"), x);

            Try("WAV 저장·읽기", () =>
            {
                var p = Path.Combine(tmp, "rt.wav"); Wav.Write(p, x); var y = Wav.Read(p);
                double err = 0; for (int i = 0; i < x.Length; i++) err = Math.Max(err, Math.Abs(x[i] - y[i]));
                Wav.Write(p, x, 48000); var z = Wav.Read(p); // 48kHz라고 적힌 파일 → 44.1kHz로 바뀌어야
                Check("WAV 저장·읽기", y.Length == x.Length && err < 1e-3 && Math.Abs(z.Length - x.Length * 44100.0 / 48000) < 5, $"길이 {y.Length}, 최대 차이 {err:0.00000}, 48k→44.1k 길이 {z.Length}");
            });

            PitchTrack pt = null;
            Try("음 높이 찾기(YIN)", () =>
            {
                var t = Stopwatch.StartNew(); pt = Dsp.Yin(x); t.Stop();
                var diffs = new List<double>(); int miss = 0, tv = 0;
                for (int i = 0; i < Math.Min(pt.Frames, truth.Length); i++)
                {
                    if (truth[i] <= 0) continue; tv++;
                    if (pt.F0[i] <= 0) { miss++; continue; }
                    diffs.Add(Math.Abs(Dsp.Midi(pt.F0[i]) - truth[i]) * 100);
                }
                diffs.Sort(); double med = diffs.Count > 0 ? diffs[diffs.Count / 2] : 999;
                Check("음 높이 찾기(YIN)", med < 15 && miss < tv * 0.15, $"가운데 오차 {med:0.0}센트, 놓친 칸 {miss}/{tv}, {t.ElapsedMilliseconds}ms(12초 노래)");
            });

            Try("음정 보정(로봇 100%)", () =>
            {
                var o = new Dsp.TuneOptions { Key = 0, Scale = Dsp.Major, Strength = 1, RetuneMs = 0, KeepVibrato = false };
                var y = Dsp.PitchCorrect(x, o, out double b, out double a);
                Wav.Write(Path.Combine(tmp, "가짜노래_음정보정_로봇.wav"), y);
                Check("음정 보정(로봇 100%)", b > 15 && a < 8 && y.Length == x.Length, $"평균 어긋남 {b:0.0} → {a:0.0}센트");
            });
            Try("음정 보정(자연스럽게)", () =>
            {
                var o = new Dsp.TuneOptions { Key = 0, Scale = Dsp.Major, Strength = 0.7, RetuneMs = 40, KeepVibrato = true };
                var y = Dsp.PitchCorrect(x, o, out double b, out double a);
                Wav.Write(Path.Combine(tmp, "가짜노래_음정보정_자연.wav"), y);
                int bad = 0, tot = 0;
                for (int i = 0; i + 4410 < x.Length; i += 4410)
                {
                    double ex = 0, ey = 0; for (int j = i; j < i + 4410; j++) { ex += x[j] * x[j]; ey += y[j] * y[j]; }
                    if (ex < 1e-3) continue; tot++; double r = Math.Sqrt(ey / ex); if (r < 0.6 || r > 1.6) bad++;
                }
                Check("음정 보정 소리 크기 유지", bad <= tot / 20, $"0.1초 칸 {tot}개 중 크기가 크게 변한 칸 {bad}개");
                Check("음정 보정(자연스럽게)", a < b * 0.75, $"평균 어긋남 {b:0.0} → {a:0.0}센트 (떨림은 남김)");
            });
            Try("음 높이 바꾸기 +2반음", () =>
            {
                var y = Dsp.Transpose(x, 2); double d = MedianShift(x, y);
                Check("음 높이 바꾸기 +2반음", Math.Abs(d - 200) < 25, $"바뀐 양 {d:0}센트 (목표 200)");
            });
            Try("목소리 톤(포먼트)", () =>
            {
                var y = Dsp.Transpose(x, 0, 3); double d = MedianShift(x, y);
                Wav.Write(Path.Combine(tmp, "가짜노래_톤가늘게.wav"), y);
                Check("목소리 톤(포먼트)", Math.Abs(d) < 25 && !y.Any(float.IsNaN), $"음 높이 변화 {d:0}센트 (0에 가까워야)");
            });
            Try("속도 바꾸기 125%", () =>
            {
                var y = Dsp.TimeStretch(x, 1.25); double d = MedianShift(x, y, 1.25);
                Check("속도 바꾸기 125%", Math.Abs(y.Length - x.Length / 1.25) < 10 && Math.Abs(d) < 25, $"길이 {x.Length / (double)SR:0.00}초 → {y.Length / (double)SR:0.00}초, 음 높이 변화 {d:0}센트");
            });
            Try("박자 맞추기", () =>
            {
                var on = Dsp.Onsets(x); double before = Dsp.TimingError(on, 100, 1);
                var y = Dsp.Quantize(x, 100, 1, 1.0, -1, out var res);
                var on2 = Dsp.Onsets(y); double after = Dsp.TimingError(on2, 100, 1);
                Wav.Write(Path.Combine(tmp, "가짜노래_박자맞춤.wav"), y);
                Check("박자 맞추기", on.Count >= 12 && after < before * 0.6, $"음 시작 {on.Count}개 찾음, 박자 어긋남 {before:0}ms → {after:0}ms (옮긴 음 {res.Moved}개)");
            });
            Try("음색(EQ·컴프·치찰음·더블링·메아리·울림)", () =>
            {
                var y = Dsp.Eq(x, 80, 2, -1, 3, 2); y = Dsp.DeEss(y, 5); y = Dsp.Compress(y, -20, 3); y = Dsp.Doubler(y, 0.3); y = Dsp.Delay(y, 300, 0.3, 0.2); y = Dsp.Reverb(y, 0.5, 0.5, 0.2);
                y = Dsp.Gate(y, -50); y = Dsp.Normalize(y, -1);
                Wav.Write(Path.Combine(tmp, "가짜노래_음색.wav"), y);
                Check("음색(EQ·컴프·치찰음·더블링·메아리·울림)", !y.Any(v => float.IsNaN(v) || float.IsInfinity(v)) && Math.Abs(Dsp.Db(Dsp.Peak(y)) + 1) < 0.1 && y.Length == x.Length, $"최대 {Dsp.Db(Dsp.Peak(y)):0.0}dB, 깨진 값 없음");
            });
            Try("구간만 편집", () =>
            {
                var y = MainForm.ApplyRegion(x, SR * 2, SR * 4, s => Dsp.Gain(s, -6), true);
                var z = MainForm.ApplyRegion(x, SR * 2, SR * 4, s => Dsp.TimeStretch(s, 2), false);
                bool outside = y.Take(SR).SequenceEqual(x.Take(SR));
                Check("구간만 편집", y.Length == x.Length && outside && Math.Abs(z.Length - (x.Length - SR)) < 20, $"같은 길이 편집 {y.Length}, 바깥 그대로 {outside}, 길이 바뀌는 편집 {z.Length}");
            });
            Try("녹음 분석(키·음역·빠르기)", () =>
            {
                var a = Dsp.Analyze(x);
                bool keyOk = (a.Key == 0 && !a.IsMinor) || (a.Key == 9 && a.IsMinor) || (a.Key == 7 && !a.IsMinor);
                Check("녹음 분석(키·음역·빠르기)", keyOk && a.LowMidi >= 58 && a.HighMidi <= 74 && a.Bpm > 0, $"키 {a.KeyText}, 음역 {Dsp.NoteName(a.LowMidi)}~{Dsp.NoteName(a.HighMidi)}, 어긋남 {a.CentsOff:0}센트, 빠르기 {a.Bpm:0}BPM(실제 100), 잡음 {a.NoiseDb:0}dB");
            });

            string lyr = null;
            Try("작사(키워드)", () =>
            {
                lyr = Lyricist.Write(new Lyricist.Options { Keywords = "바다, 첫사랑, 여름", Mood = "설렘", Genre = "발라드", Structure = Lyricist.Structures[2], Seed = 1 });
                var lines = lyr.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                bool hasKey = lyr.Contains("바다"), secs = lyr.Contains("[1절]") && lyr.Contains("[후렴]") && lyr.Contains("[브릿지]");
                bool josa = !lyr.Contains("바다을") && !lyr.Contains("바다이 ") && !lyr.Contains("첫사랑를") && !lyr.Contains("{");
                var tr = Lyricist.Write(new Lyricist.Options { Keywords = "고향", Mood = "슬픔", Genre = "트로트", Seed = 2 });
                Check("작사(키워드)", hasKey && secs && josa && lines.Count >= 20 && tr.Contains("고향이여"), $"{lines.Count}줄, 키워드 들어감 {hasKey}, 구간 {secs}, 조사 맞음 {josa}, 트로트 '고향이여' {tr.Contains("고향이여")}");
                File.WriteAllText(Path.Combine(tmp, "가사_예시.txt"), lyr + "\n\n----- 트로트 -----\n" + tr, new UTF8Encoding(true));
            });

            Try("작곡(장르 8개)", () =>
            {
                var res = new List<string>(); bool ok = true;
                foreach (var g in Composer.Genres)
                {
                    var s = Composer.Compose(new SongIdea { Genre = g, Mood = "밝음", Length = "짧게(약 1분)", Seed = 1 });
                    var w = Composer.Render(s);
                    double secs = w.Length / (double)SR, expect = (s.TotalBars * 4 + 2) * s.SecPerBeat;
                    bool good = s.Melody.Count > 10 && s.Drums.Count > 0 && Math.Abs(secs - expect) < 0.5 && Dsp.Peak(w) > 0.5 && !w.Any(float.IsNaN);
                    ok &= good; res.Add($"{g} {s.Bpm}BPM {secs:0}초{(good ? "" : "(문제)")}");
                    if (g == "발라드" || g == "댄스팝" || g == "트로트") Wav.Write(Path.Combine(tmp, "작곡_" + g + ".wav"), w);
                }
                Check("작곡(장르 8개)", ok, string.Join(", ", res));
            });
            Try("가사에 멜로디 붙이기 + MIDI", () =>
            {
                var s = Composer.Compose(new SongIdea { Genre = "발라드", Mood = "설렘", Lyrics = lyr, Seed = 1 });
                int syl = lyr.Split('\n').Where(l => !l.Trim().StartsWith("[")).Sum(l => Composer.Syllables(l).Count);
                int notes = s.Melody.Count(n => n.Syl != null);
                var p = Path.Combine(tmp, "작곡_가사멜로디.mid"); Composer.SaveMidi(s, p);
                var b = File.ReadAllBytes(p);
                bool midiOk = Encoding.ASCII.GetString(b, 0, 4) == "MThd" && Encoding.ASCII.GetString(b, 14, 4) == "MTrk" && b[11] == 5;
                Wav.Write(Path.Combine(tmp, "작곡_가사멜로디.wav"), Composer.Render(s));
                File.WriteAllText(Path.Combine(tmp, "작곡_코드표.txt"), s.Summary + "\n\n" + s.Chart, new UTF8Encoding(true));
                bool overlap = false; var mel = s.Melody.OrderBy(n => n.Beat).ToList();
                for (int i = 1; i < mel.Count; i++) if (mel[i].Beat < mel[i - 1].Beat + 0.01) overlap = true;
                Check("가사에 멜로디 붙이기 + MIDI", notes == syl && midiOk && !overlap && s.Chart.Contains("♪"), $"가사 {syl}글자 → 음 {notes}개, MIDI {b.Length}바이트 트랙 5개 {midiOk}, 겹친 음 없음 {!overlap}");
            });
            Try("직접 코드·아이디어 읽기", () =>
            {
                var idea = new SongIdea(); var notes = new List<string>();
                Composer.ReadIdeaText("비 오는 날 혼자 걷는 잔잔한 발라드, 여자 목소리", idea, notes);
                idea.CustomChords = "Am F C G";
                var s = Composer.Compose(idea);
                bool chords = s.Sections[1].Chords.Take(4).SequenceEqual(new[] { "Am", "F", "C", "G" });
                var ci = new SongIdea(); var cn = ClaudeCli.ApplyIdea("장르=시티팝;분위기=설렘;빠르기=104;키=D;단조=아니오;코드=Dmaj7 Bm7 Em7 A7\n밤 드라이브 느낌", ci);
                Check("직접 코드·아이디어 읽기", idea.Genre == "발라드" && idea.Voice == "여자" && chords && ci.Genre == "시티팝" && ci.Bpm == 104 && ci.Key == 2, $"아이디어→ {idea.Genre}/{idea.Mood}/{idea.Voice}, 코드 {string.Join(" ", s.Sections[1].Chords.Take(4))}, 클로드 답 읽기 {string.Join(",", cn)}");
            });
            Try("메트로놈", () => { var m = Composer.Metronome(120, 2); Check("메트로놈", Math.Abs(m.Length - 4 * SR) < 5 && Dsp.Peak(m) > 0.3, $"{m.Length / (double)SR:0.00}초"); });
            Try("마이크 목록", () => { var d = WinMM.InputDevices(); Check("마이크 목록", true, d.Count + "개: " + string.Join(", ", d)); });
            Try("마이크·헤드셋 알림 등록", () =>
            {
                using (var w = new DeviceWatcher())
                {
                    var l = w.Active(); var wave = WinMM.InputDevices();
                    int matched = wave.Count(n => l.Any(d => d.Capture && DeviceWatcher.MatchIndex(new[] { n }, d.Name) == 0));
                    Check("마이크·헤드셋 알림 등록", w.Listening && l.Count > 0 && l.All(d => !string.IsNullOrEmpty(d.Name)) && matched == wave.Count,
                        $"윈도우 알림 받기 {w.Listening}, 지금 연결: {DeviceWatcher.Summary(l)}, 마이크 이름 맞춤 {matched}/{wave.Count}");
                }
            });
            Try("연결·빠짐 알림 글", () =>
            {
                var before = new List<DeviceWatcher.Dev> { new DeviceWatcher.Dev { Id = "a", Name = "마이크(Realtek)", Capture = true }, new DeviceWatcher.Dev { Id = "s", Name = "스피커(Realtek)" } };
                var after = new List<DeviceWatcher.Dev> { before[0], new DeviceWatcher.Dev { Id = "h", Name = "헤드셋 마이크(USB Audio)", Capture = true }, new DeviceWatcher.Dev { Id = "hp", Name = "헤드셋(USB Audio)" } };
                var m1 = DeviceWatcher.Describe(before, after); var m2 = DeviceWatcher.Describe(after, before);
                int pick = DeviceWatcher.MatchIndex(new[] { "마이크(Realtek High Definition Aud", "헤드셋 마이크(USB Audio)" }, "헤드셋 마이크(USB Audio)");
                int pickLong = DeviceWatcher.MatchIndex(new[] { "마이크(Realtek High Definition Aud" }, "마이크(Realtek High Definition Audio)");
                bool ok = m1.Contains("🎤 마이크 연결됨: 헤드셋 마이크(USB Audio)") && m1.Contains("🎧 스피커·이어폰 연결됨: 헤드셋(USB Audio)") && m1.Contains("🔌 스피커·이어폰 빠짐: 스피커(Realtek)")
                    && m2.Contains("🔌 마이크 빠짐: 헤드셋 마이크(USB Audio)") && pick == 1 && pickLong == 0;
                Check("연결·빠짐 알림 글", ok, "꽂을 때: " + string.Join(" / ", m1) + "  | 뺄 때: " + string.Join(" / ", m2) + $"  | 새 마이크 고르기 {pick}, 잘린 이름 맞춤 {pickLong}");
            });
            // ───── v0.2.0 ─────
            Try("느낌별 음색 8개", () =>
            {
                var x = FakeVoice(out _, 6, 5); var parts = new List<string>(); bool ok = true;
                for (int i = 0; i < Extras.Vibes.Length; i++)
                {
                    var t0 = Stopwatch.StartNew(); var y = Extras.Vibe(x, i, Extras.Vibes[i].Rec); t0.Stop();
                    double d = 0; for (int k = 0; k < x.Length; k++) d += Math.Abs(y[k] - x[k]); d /= x.Length;
                    bool good = y.Length == x.Length && !y.Any(v => float.IsNaN(v) || Math.Abs(v) > 1.01f) && d > 0.003;
                    ok &= good; parts.Add($"{i + 1}:{t0.ElapsedMilliseconds}ms/{d:0.000}");
                    if (i == 0) Wav.Write(Path.Combine(tmp, "느낌_통기타.wav"), y);
                }
                var lo = Extras.Vibe(x, 3, 20); var hi = Extras.Vibe(x, 3, 120); double dl = 0, dh = 0;
                for (int k = 0; k < x.Length; k++) { dl += Math.Abs(lo[k] - x[k]); dh += Math.Abs(hi[k] - x[k]); }
                Check("느낌별 음색 8개", ok && dh > dl && Extras.Vibes.All(v => !v.Name.Contains("목소리 ")), string.Join(" ", parts) + $" · 세기 20%→120% 바뀜 {dl / x.Length:0.000}→{dh / x.Length:0.000}");
            });
            Try("한 번 누르기(자르기·숨소리)", () =>
            {
                var v = FakeVoice(out _, 6, 7); var x = new float[v.Length + 6 * SR]; Array.Copy(v, 0, x, 3 * SR, v.Length);
                var r = new Random(1); for (int i = 0; i < x.Length; i++) x[i] += (float)((r.NextDouble() * 2 - 1) * 0.003);
                var y = Extras.TrimSilence(x, out int st, out int en);
                var b = Extras.BreathReduce(x, 12); double before = 0, after = 0; for (int i = SR / 2; i < 2 * SR; i++) { before += x[i] * x[i]; after += b[i] * b[i]; }
                double redDb = 10 * Math.Log10(before / Math.Max(1e-12, after));
                var e = Extras.Echo(v, 300);
                Check("한 번 누르기(자르기·숨소리)", y.Length < x.Length * 0.7 && st > 2 * SR && redDb > 8 && e.Length == v.Length,
                    $"자르기 {x.Length / (double)SR:0.0}초 → {y.Length / (double)SR:0.0}초, 숨소리 {redDb:0.0}dB 줄임, 울림 ok");
            });
            Try("AI 가이드 노래", () =>
            {
                var s = Composer.Compose(new SongIdea { Genre = "발라드", Mood = "설렘", Lyrics = "[1절]\n조용한 밤 작은 골목에 서서\n너를 기다려 별을 세어 보네\n[후렴]\n사랑해 오늘도 내일도", Seed = 1 });
                var t0 = Stopwatch.StartNew(); var y = Singer.Sing(s); t0.Stop();
                Wav.Write(Path.Combine(tmp, "AI가이드.wav"), y);
                var pt = Dsp.Yin(y); double spb = s.SecPerBeat; int hit = 0, tot = 0;
                foreach (var n in s.Melody.Where(m => m.Len * spb > 0.25))
                {
                    var fs = new List<double>(); int a = (int)((n.Beat * spb + 0.08) * SR / PitchTrack.Hop), bb = (int)(((n.Beat + n.Len) * spb - 0.06) * SR / PitchTrack.Hop);
                    for (int f = a; f < bb && f < pt.F0.Length; f++) if (pt.F0[f] > 0) fs.Add(69 + 12 * Math.Log(pt.F0[f] / 440, 2));
                    if (fs.Count == 0) continue; tot++; fs.Sort(); if (Math.Abs(fs[fs.Count / 2] - n.Midi) < 0.6) hit++;
                }
                Check("AI 가이드 노래", tot > 5 && hit >= tot * 0.85 && !y.Any(float.IsNaN), $"음 {tot}개 중 {hit}개 음 높이 맞음, {y.Length / (double)SR:0}초를 {t0.ElapsedMilliseconds}ms에 만듦");
            });
            Try("노래방 가사 줄", () =>
            {
                var s = Composer.Compose(new SongIdea { Genre = "발라드", Mood = "설렘", Lyrics = lyr, Seed = 1 });
                var ls = Singer.LyricLines(s); bool order = true;
                for (int i = 1; i < ls.Count; i++) if (ls[i].T0 < ls[i - 1].T0 || ls[i].T1 <= ls[i].T0) order = false;
                int lines = lyr.Split('\n').Count(l => l.Trim().Length > 0 && !l.Trim().StartsWith("["));
                Check("노래방 가사 줄", ls.Count == lines && order && ls.All(l => l.Notes.Count > 0), $"가사 {lines}줄 → {ls.Count}줄, 첫 줄 {(ls.Count > 0 ? ls[0].T0 : 0):0.0}초 '{(ls.Count > 0 ? ls[0].Text : "")}'");
            });
            Try("조사 과/와", () =>
            {
                var bad = new List<string>(); int seen = 0;
                foreach (var seed in new[] { 1, 2, 3, 4, 5, 6 })
                {
                    var t = Lyricist.Write(new Lyricist.Options { Keywords = "라면, 바다, 친구, 별", Mood = "설렘", Genre = "발라드", Seed = seed });
                    foreach (var w in new[] { "라면와", "바다과", "친구과", "별와" }) if (t.Contains(w)) bad.Add(w);
                    foreach (var w in new[] { "라면과", "바다와", "친구와", "별과" }) if (t.Contains(w)) seen++;
                }
                Check("조사 과/와", bad.Count == 0, bad.Count == 0 ? $"받침 따라 과/와 맞음 (씨앗 6개, 맞게 쓴 곳 {seen})" : "틀림: " + string.Join(",", bad.Distinct()));
            });
            // ───── v0.3.0 ─────
            Try("노래 파일 열기(mp3·m4a)", () =>
            {
                var v = FakeVoice(out _, 20, 9); var wp = Path.Combine(tmp, "열기시험.wav"); Wav.Write(wp, v);
                string ff = null; foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) { try { var p = Path.Combine(d.Trim(), "ffmpeg.exe"); if (d.Trim().Length > 0 && File.Exists(p)) { ff = p; break; } } catch { } }
                if (ff == null) { Check("노래 파일 열기(mp3·m4a)", true, "ffmpeg가 없어 mp3·m4a 시험 파일을 못 만듦(건너뜀) — wav만 확인"); return; }
                var parts = new List<string>(); bool ok = true;
                foreach (var (ext, args) in new[] { (".mp3", "-c:a libmp3lame -b:a 128k"), (".m4a", "-c:a aac -b:a 128k"), (".wav", "-c:a pcm_s16le -ar 48000 -ac 2") })
                {
                    var op = Path.Combine(tmp, "열기시험_변환" + ext);
                    var psi = new ProcessStartInfo(ff, $"-y -v error -i \"{wp}\" {args} \"{op}\"") { UseShellExecute = false, CreateNoWindow = true }; Process.Start(psi).WaitForExit();
                    var t0 = Stopwatch.StartNew(); var x = ext == ".wav" ? MediaFile.Read(op) : MediaFile.ReadMF(op); t0.Stop();
                    var pa = Dsp.Analyze(x); bool good = Math.Abs(x.Length / (double)SR - 20) < 0.25 && pa.VoicedRatio > 0.3;
                    ok &= good; parts.Add($"{ext} {x.Length / (double)SR:0.00}초 {t0.ElapsedMilliseconds}ms 키 {Dsp.NoteShort[pa.Key]}");
                }
                Check("노래 파일 열기(mp3·m4a)", ok, string.Join(" · ", parts) + " (윈도우 기본 기능으로 풂)");
            });
            Try("긴 노래 4분 편집", () =>
            {
                var x = FakeVoice(out _, 240, 11); var parts = new List<string>(); var tAll = Stopwatch.StartNew();
                void T(string n, Func<float[]> f) { var t = Stopwatch.StartNew(); var y = f(); t.Stop(); parts.Add($"{n} {t.Elapsed.TotalSeconds:0.0}초"); if (y.Any(float.IsNaN)) throw new Exception(n + " NaN"); }
                T("분석", () => { Dsp.Analyze(x); return x; });
                T("음정", () => Dsp.PitchCorrect(x, new Dsp.TuneOptions { Key = 0, Scale = Dsp.Major, Strength = 0.7, RetuneMs = 40, KeepVibrato = true }, out _, out _));
                T("박자", () => Dsp.Quantize(x, 100, 0.5, 0.7, -1, out _));
                T("느낌", () => Extras.Vibe(x, 0, 70));
                T("숨소리", () => Extras.BreathReduce(x, 12));
                T("자르기", () => Extras.TrimSilence(x, out _, out _));
                tAll.Stop();
                Check("긴 노래 4분 편집", tAll.Elapsed.TotalSeconds < 120, string.Join(" · ", parts));
            });
            Try("사람 목소리 노래로 바꾸기(모델 없이)", () =>
            {
                // 읽은 말 대신 가짜 '아' 소리 3글자(말하듯 높낮이 있음)를 멜로디 3음으로
                var v = FakeVoice(out _, 2.4, 13, 160); var words = new List<(double, double, string)> { (0.2, 2.2, "가나다") };
                var bd = HumanSinger.Syllabify(v, words, 3, out var ends);
                var notes = new List<(double, double, double)> { (0, 0.8, 60), (0.8, 0.8, 64), (1.6, 1.2, 67) };
                var y = HumanSinger.RenderLine(v, bd, ends, notes, out _);
                var pt = Dsp.Yin(y); int hit = 0;
                foreach (var (t, d, m) in notes) { var fs = new List<double>(); for (int f = (int)((t + 0.15) * 100); f < (int)((t + d - 0.1) * 100) && f < pt.F0.Length; f++) if (pt.F0[f] > 0) fs.Add(Dsp.Midi(pt.F0[f])); if (fs.Count > 0) { fs.Sort(); if (Math.Abs(fs[fs.Count / 2] - m) < 0.5) hit++; } }
                Check("사람 목소리 노래로 바꾸기(모델 없이)", hit == 3 && y.Length >= (int)(2.8 * SR), $"음 3개 중 {hit}개 맞음, 길이 {y.Length / (double)SR:0.00}초, 글자 경계 " + string.Join(" ", bd.Select(b => (b / (double)SR).ToString("0.00"))) + $" · 모델 있음 {HumanSinger.Available}");
            });
            Try("클로드 점검 준비(숫자·양식)", () =>
            {
                var sine = new float[SR * 4]; for (int i = 0; i < sine.Length; i++) sine[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 997 * i / SR));
                double lu = SongReview.Lufs(sine);
                string lyr = "[1절]\n조용한 밤 작은 골목에 서서\n너를 기다려 별을 세어 보네\n[후렴]\n사랑해 오늘도 내일도\n사랑해 오늘도 내일도";
                var s = Composer.Compose(new SongIdea { Genre = "발라드", Mood = "설렘", Lyrics = lyr, Seed = 1, Length = "짧게(약 1분)" });
                var v = FakeVoice(out _, 10, 4); var a = Dsp.Analyze(v);
                var f = SongReview.Facts(lyr, s, v, a);
                var r = SongReview.Parse(SampleReview);
                bool ok = Math.Abs(lu - (-9.03)) < 0.3 && f.Contains("4: 사랑해 오늘도 내일도") && f.Contains("첫 후렴 시작") && f.Contains("LUFS") && f.Contains("'사랑해 오늘도 내일도' 2번")
                          && r.Scores.Count == 5 && r.Top.Count == 3 && r.Parts.Count == 5 && r.Top[1].Go == "작사:5" && r.OneLine.Length > 0 && SongReview.Prompt(f, true, "", true).Contains("따라 하라거나");
                Check("클로드 점검 준비(숫자·양식)", ok, $"사인파 크기 {lu:0.00} LUFS(기준 -9.03) · 숫자 {f.Split('\n').Length}줄 · 답 읽기 점수 {r.Scores.Count}·먼저 {r.Top.Count}·칸 {r.Parts.Count}");
            });
            Try("클로드 찾기", () => { var c = ClaudeCli.FindExe(); Check("클로드 찾기", true, c ?? "없음(내장 작사만 됨)"); });

            sw.Stop();
            sb.AppendLine($"\n결과: 통과 {pass} · 실패 {fail} · {sw.Elapsed.TotalSeconds:0.0}초");
            sb.AppendLine("시험 소리 파일: " + tmp);
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
            return fail == 0 ? 0 : 1;
        }

        /// <summary>두 소리의 음 높이 차이(센트, 가운데값). stretch: y가 몇 배 빨라졌는지</summary>
        static double MedianShift(float[] x, float[] y, double stretch = 1)
        {
            var a = Dsp.Yin(x); var b = Dsp.Yin(y); var d = new List<double>();
            for (int i = 0; i < a.Frames; i++)
            {
                int j = (int)Math.Round(i / stretch); if (j >= b.Frames) break;
                if (a.F0[i] > 0 && b.F0[j] > 0) d.Add((Dsp.Midi(b.F0[j]) - Dsp.Midi(a.F0[i])) * 100);
            }
            d.Sort(); return d.Count > 0 ? d[d.Count / 2] : 9999;
        }
    }
}
