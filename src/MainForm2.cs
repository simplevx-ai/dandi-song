using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Dandi
{
    // v0.2.0: 노래방 가사·AI 가이드 노래·같이 틀 소리 켜고 끄기·한 번 누르기·느낌별 음색
    partial class MainForm
    {
        float[] songSing;                 // AI 가이드 목소리(작곡마다 새로)
        KaraokeView kv;
        CheckBox chkPBack, chkPGuide, chkPMel, chkPClick, chkAutoPlay;
        ComboBox cboGuideVoice; bool singing; string singKind;
        NumericUpDown numGuideVol;
        int kBase = -1;                   // 노래방 시계: 재생 위치 + kBase = 노래 안 시각(샘플). -1 = 꺼짐
        bool aiPlaying; int lastVibe = -1; bool lastWasVibe; TrackBar tbVibe; Label lblVibe;
        static readonly float[] Empty = new float[0];

        // ───── 같이 틀 소리 줄 ─────
        FlowLayoutPanel GuideBar()
        {
            var b = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 0, 4, 4), BackColor = Soft };
            CheckBox C(string t, bool on, string tip) { var c = new CheckBox { Text = t, AutoSize = true, Checked = on, Margin = new Padding(6, 9, 3, 3) }; c.CheckedChanged += (s, e) => LiveRemix(); Tip(c, tip); return c; }
            chkPBack = C("🎹 반주", true, "녹음·듣기 때 작곡 탭 반주를 틉니다. 녹음 중에도 켜고 끌 수 있어요.");
            chkPGuide = C("🤖 AI 가이드 노래", true, "AI가 가사를 멜로디대로 불러 줍니다. 익숙해지면 끄고 불러 보세요. 녹음 중에도 켜고 끌 수 있어요.");
            chkPMel = C("🎵 멜로디(악기)", false, "따라 부를 음을 악기 소리로 알려 줍니다.");
            chkPClick = C("🥁 박자 소리", false, "박자마다 '똑' 소리를 냅니다.");
            numGuideVol = Num(0, 100, 70, 0, 10, 60); numGuideVol.ValueChanged += (s, e) => LiveRemix(); Tip(numGuideVol, "AI 가이드 목소리 크기(%).");
            bool hum = HumanSinger.Available;
            cboGuideVoice = Combo(160, "사람 목소리 · 여자", "사람 목소리 · 남자", "기계 목소리 (빠름)", "🎤 AI 가수 · 여자 (진짜 노래)", "🎤 AI 가수 · 남자 (진짜 노래)"); cboGuideVoice.SelectedIndex = hum ? 0 : 2; cboGuideVoice.DropDownWidth = 240; // 칸은 그대로, 펼친 목록만 넓게(줄 바뀜 막기)
            cboGuideVoice.SelectedIndexChanged += (s, e) =>
            {
                if (!HumanSinger.Available && cboGuideVoice.SelectedIndex < 2) { cboGuideVoice.SelectedIndex = 2; Msg("사람 목소리는 이 PC에 Qwen 목소리 모델(쇼츠메이커\\qwen_env·qwen_models)이 있어야 해요. 지금은 기계 목소리만 됩니다."); return; }
                if (!AceSinger.Available && cboGuideVoice.SelectedIndex >= 3) { cboGuideVoice.SelectedIndex = HumanSinger.Available ? 0 : 2; Msg("AI 가수는 이 PC에 ACE-Step 모델(클로드\\노래모델\\ACE-Step-1.5)과 그래픽카드가 있어야 해요."); return; }
                songSing = null;
            };
            Tip(cboGuideVoice, (hum ? "사람 목소리: 이 PC 그래픽카드로 Qwen 목소리가 가사를 읽고, 작곡한 멜로디 음 높이·길이에 맞춰 노래로 바꿔요. 처음엔 1~2분, 같은 가사는 다음부터 바로. 기계 목소리: 빠르지만 발음이 흐려요."
                : "이 PC에는 사람 목소리 모델이 없어 기계 목소리만 됩니다.")
                + (AceSinger.Available ? "\n🎤 AI 가수: ACE-Step(0.6B)이 가사를 진짜 가수처럼 불러요(1~2분). 빠르기·조·장르는 작곡 탭 그대로지만 멜로디는 AI가 새로 지어요. 같은 가사는 다음부터 바로." : ""));
            var bAi = Btn("🤖 AI가 먼저 불러 주기", async (s, e) => await PlayAi(), Navy); Tip(bAi, "녹음 전에 AI가 가사를 멜로디대로 먼저 불러 줍니다. 위 가사 칸이 노래방처럼 밝아져요.");
            var bAiStop = Btn("■ 그만", (s, e) => StopPlay());
            b.Controls.AddRange(new Control[] { L("같이 틀 소리", true, Navy), chkPBack, chkPGuide, chkPMel, chkPClick, L("크기"), numGuideVol, L("%"), L("AI 목소리"), cboGuideVoice, bAi, bAiStop });
            return b;
        }

        /// <summary>켠 것만 섞은 반주(같이 틀 소리)</summary>
        float[] MixParts(bool forceGuide = false)
        {
            if (song == null) return chkPClick.Checked ? Composer.Metronome((int)numBpm.Value, 200) : null;
            int n = Math.Max(songBack.Length, songSing?.Length ?? 0); var y = new float[n]; bool any = false; // AI 가수 노래는 작곡보다 길 수 있음
            void Add(float[] p, double g) { if (p == null || g <= 0) return; any = true; int m = Math.Min(n, p.Length); for (int i = 0; i < m; i++) y[i] += (float)(p[i] * g); }
            if (chkPBack.Checked) Add(songBack, 0.75);
            if (chkPGuide.Checked || forceGuide) Add(songSing, 1.0 * (double)numGuideVol.Value / 70);
            if (chkPMel.Checked && songFull != null) { var mel = new float[n]; for (int i = 0; i < Math.Min(n, songFull.Length); i++) mel[i] = songFull[i] - songBack[i]; Add(mel, 0.6); }
            if (chkPClick.Checked) Add(Composer.Metronome(song.Bpm, song.TotalBars + 2), 0.6);
            if (!any) return new float[n]; // 다 꺼도 시간은 흐르게(나중에 켤 수 있게)
            float pk = Dsp.Peak(y); if (pk > 0.98f) for (int i = 0; i < n; i++) y[i] *= 0.98f / pk;
            return y;
        }

        /// <summary>녹음·재생 중에 켜고 끄면 지금 나오는 소리에 바로 반영</summary>
        void LiveRemix()
        {
            if (!player.Playing || song == null) return;
            bool songPlay = aiPlaying || (rec != null && cboBacking.SelectedIndex == 1); // AI 가이드 듣기·녹음 중에만
            if (!songPlay || (chkPGuide.Checked && songSing == null)) return;
            player.Rewrite(MixParts(aiPlaying));
        }

        async Task<bool> EnsureSing()
        {
            if (song == null) return false;
            int vi = cboGuideVoice.SelectedIndex; string kind = vi == 2 ? "machine" : vi == 0 ? "female" : vi == 1 ? "male" : vi == 3 ? "ace_female" : "ace_male";
            if (songSing != null && singKind == kind) return true;
            if (singing) { SetStatus("⏳ AI 목소리를 만드는 중이에요. 조금만 기다려 주세요."); return false; }
            var s = song; string voice = s.Idea?.Voice; singing = true; UseWaitCursor = true;
            try
            {
                if (kind.StartsWith("ace"))
                {
                    SetStatus("⏳ AI 가수가 노래를 부르는 중… (1~2분, 같은 가사는 다음부터 바로)");
                    try
                    {
                        string sum = null;
                        var y = await Task.Run(() => AceSinger.Sing(s, kind == "ace_female", m => BeginInvoke(new Action(() => SetStatus("⏳ " + m))), out sum));
                        if (song != s) return false;
                        songSing = y; singKind = kind;
                        // AI 가수는 멜로디·박자를 새로 지어 불러 작곡 반주·멜로디와 안 맞음 → 끔(다시 켤 수 있음)
                        chkPBack.Checked = false; chkPMel.Checked = false;
                        SetStatus("✔ AI 가이드 준비: " + sum + " · 작곡 반주는 꺼 뒀어요(AI 가수는 멜로디를 새로 지어 불러 박자가 안 맞음, 다시 켤 수 있음)"); return true;
                    }
                    catch (Exception ex)
                    {
                        if (song != s) return false;
                        kind = HumanSinger.Available ? (kind == "ace_female" ? "female" : "male") : "machine";
                        SetStatus("⚠ AI 가수 실패 → " + (kind == "machine" ? "기계" : "사람") + " 목소리로 대신 불러요. (" + ex.Message + ")");
                    }
                }
                if (kind == "female" || kind == "male")
                {
                    SetStatus("⏳ 사람 목소리 AI가 가사를 부르는 중… (처음엔 1~2분, 같은 가사는 다음부터 바로)");
                    try
                    {
                        string sum = null;
                        var y = await Task.Run(() => HumanSinger.Sing(s, kind == "female", m => BeginInvoke(new Action(() => SetStatus("⏳ " + m))), out sum));
                        if (song != s) return false;
                        songSing = y; singKind = kind; SetStatus("✔ AI 가이드 준비: " + sum); return true;
                    }
                    catch (Exception ex) { SetStatus("⚠ 사람 목소리 실패 → 기계 목소리로 대신 불러요. (" + ex.Message + ")"); }
                }
                SetStatus("⏳ AI가 가사를 부르는 중… (기계 목소리, 몇 초)");
                songSing = await Task.Run(() => Singer.Sing(s, voice)); singKind = kind; return song == s;
            }
            catch (Exception ex) { SetStatus("⚠ AI 가이드 실패: " + ex.Message); return false; }
            finally { singing = false; UseWaitCursor = false; }
        }

        async Task PlayAi()
        {
            if (busy || rec != null) return;
            if (song == null)
            {
                if (string.IsNullOrWhiteSpace(txtLyrics.Text)) { Msg("먼저 [작사] 탭에서 가사를 만들거나 [작곡] 탭에서 작곡해 주세요."); return; }
                chkUseLyrics.Checked = true; SetStatus("가사에 맞춰 먼저 작곡할게요…"); await DoCompose(false); tabs.SelectedIndex = 0; if (song == null) return;
            }
            if (!await EnsureSing()) return;
            StopPlay();
            if (!player.Play(MixParts(true), 0, out string err)) { Msg(err); return; }
            aiPlaying = true; kBase = AceGuide ? -1 : 0; playBase = -1; // AI 가수는 박자가 작곡과 달라 노래방 밝히기 끔
            SetStatus("🤖 AI가 먼저 부르는 중 — 가사를 보며 익힌 뒤 [● 녹음]을 누르세요." + (singKind == "machine" ? " (기계 목소리라 발음이 흐려요. 'AI 목소리'에서 사람 목소리나 AI 가수를 고르면 더 자연스러워요)" : AceGuide ? " (AI 가수는 멜로디를 새로 지어 불러요. 가사 칸은 밝아지지 않아요)" : ""));
        }

        /// <summary>지금 AI 가이드가 AI 가수(ACE-Step) 노래인지 — 박자가 작곡과 달라 노래방 밝히기를 끔</summary>
        bool AceGuide => songSing != null && singKind != null && singKind.StartsWith("ace");

        void KaraokeRefresh()
        {
            if (kv == null) return;
            if (song != null) { var ls = Singer.LyricLines(song); if (ls.Count > 0) { kv.SetLines(ls, "작곡한 멜로디에 맞춰 밝아져요"); return; } }
            var lines = (txtLyrics?.Text ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !(l.StartsWith("[") && l.EndsWith("]"))).ToList();
            kv.SetStatic(lines, lines.Count > 0 ? "작곡하면 노래에 맞춰 줄이 밝아져요" : "가사가 없어요. [작사] 탭에서 만들면 여기에 크게 보여요.");
        }

        void KaraokeTick()
        {
            if (kv == null || kv.Hold) return;
            if (kBase >= 0 && player.Playing) kv.SetTime((kBase + player.StartSample + player.Position) / (double)SR);
            else if (kv.Time >= 0) kv.SetTime(-1);
        }

        // ───── ⚡ 한 번 누르기 ─────
        TabPage QuickPage()
        {
            var pg = Page("⚡ 한 번 누르기");
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
            chkAutoPlay = new CheckBox { Text = "누르면 바로 듣기", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 12, 3) };
            top.Controls.Add(chkAutoPlay); top.Controls.Add(Note("누르면 바로 적용돼요(구간을 골랐으면 그 구간만). 마음에 안 들면 [↶ 되돌리기]."));
            var g = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(6) };
            (string t, string q, string tip)[] items =
            {
                ("🎯 음정 살짝 맞추기", "tuneSoft", "음정을 50%만, 천천히 맞춥니다. 사람 맛이 남아요."),
                ("🎯 음정 딱 맞추기", "tuneHard", "음정을 거의 정확하게 맞춥니다(떨림도 펴짐)."),
                ("🥁 박자 맞추기", "beat", "음 시작을 8분음표 칸에 70% 끌어다 맞춥니다."),
                ("☀ 목소리 밝게", "bright", "고음·공기감을 올리고 중음을 살짝 줄입니다."),
                ("🔥 따뜻하게", "warm", "저음을 올리고 날카로운 고음을 줄입니다."),
                ("🎤 울림 (노래방)", "echo", "박자에 맞춘 메아리 + 노래방 울림."),
                ("🧹 잡음 지우기", "noise", "노래 없는 곳의 작은 잡음을 조용히 합니다."),
                ("🔊 소리 크기 맞추기", "level", "작은 소리·큰 소리 차이를 줄이고 크기를 맞춥니다."),
                ("💨 숨소리 줄이기", "breath", "노래 사이 숨소리·바람 소리만 낮춥니다."),
                ("✂ 앞뒤 빈 곳 자르기", "trim", "앞뒤 조용한 곳을 잘라 냅니다(반주에 맞춰 부른 녹음은 앞을 자르지 않고 조용히만)."),
                ("⬆ 한 키 올리기", "keyUp", "반음 하나 올립니다."),
                ("⬇ 한 키 내리기", "keyDown", "반음 하나 내립니다."),
            };
            foreach (var it in items) { var b = Btn(it.t, async (s, e) => await Quick(it.q), null, 190); b.Font = new Font("Malgun Gothic", 10.5f, FontStyle.Bold); b.AutoSize = false; b.Size = new Size(190, 40); Tip(b, it.tip); g.Controls.Add(b); }
            foreach (var bb in new[] { Btn("↶ 되돌리기", (s, e) => Undo()), Btn("▶ 듣기", (s, e) => Play(), Blue) }) { bb.AutoSize = false; bb.Size = new Size(190, 40); g.Controls.Add(bb); }
            pg.Controls.Add(g); pg.Controls.Add(top); return pg;
        }

        bool SongMode => cboBacking.SelectedIndex is 1 or 2 or 3;

        async Task Quick(string q)
        {
            lastWasVibe = false;
            if (vocal.Length == 0) { Msg("먼저 [● 녹음]을 하거나 [열기]로 노래 파일을 넣으세요."); return; }
            int from = wave.HasSel ? wave.SelStart : 0; bool ok;
            switch (q)
            {
                case "tuneSoft":
                case "tuneHard":
                    {
                        if (ana == null && cboKey.SelectedIndex == 0) await AnalyzeNow(false);
                        var o = TuneOpts(); bool hard = q == "tuneHard";
                        o.Strength = hard ? 0.95 : 0.5; o.RetuneMs = hard ? 15 : 70; o.KeepVibrato = !hard; double b = 0, a = 0;
                        ok = await DoEdit(hard ? "음정 딱 맞추기" : "음정 살짝 맞추기", x => Dsp.PitchCorrect(x, o, out b, out a), true);
                        if (ok) SetStatus($"✔ {(hard ? "음정 딱 맞추기" : "음정 살짝 맞추기")}: 평균 {b:0}센트 → {a:0}센트. 마음에 안 들면 [↶ 되돌리기]");
                        break;
                    }
                case "beat":
                    {
                        double bpm = song != null && SongMode ? song.Bpm : (double)numBpm.Value, g0 = SongMode ? -from / (double)SR : -1;
                        ok = await DoEdit("박자 맞추기", x => Dsp.Quantize(x, bpm, 0.5, 0.7, g0, out _), false); break;
                    }
                case "bright": ok = await DoEdit("목소리 밝게", x => Dsp.Eq(x, 80, 0, -1, 3, 3), true); break;
                case "warm": ok = await DoEdit("따뜻하게", x => Dsp.Eq(x, 70, 3, -1, -2, -1), true); break;
                case "echo": { double ms = song != null ? song.SecPerBeat * 500 : 260; ok = await DoEdit("울림 (노래방)", x => Extras.Echo(x, ms), true); break; }
                case "noise": { double gdb = ana != null ? Math.Min(-40, Math.Max(-70, ana.NoiseDb + 8)) : (double)numGate.Value; ok = await DoEdit("잡음 지우기", x => Dsp.Gate(x, gdb), true); break; }
                case "level": ok = await DoEdit("소리 크기 맞추기", x => Dsp.Normalize(Dsp.Compress(x, -12 - 18 * 0.45, 1.5 + 4.5 * 0.45), -1), true); break;
                case "breath": ok = await DoEdit("숨소리 줄이기", x => Extras.BreathReduce(x, 12), true); break;
                case "keyUp": ok = await DoEdit("한 키 올리기", x => Dsp.Transpose(x, 1, 0), true); break;
                case "keyDown": ok = await DoEdit("한 키 내리기", x => Dsp.Transpose(x, -1, 0), true); break;
                case "trim":
                    {
                        bool keepStart = SongMode && song != null;
                        ok = await DoEdit("앞뒤 빈 곳 자르기", x =>
                        {
                            var y = Extras.TrimSilence(x, out int st, out int en);
                            if (!keepStart) return y;
                            var z = new float[en]; Array.Copy(y, 0, z, st, Math.Min(y.Length, en - st)); return z; // 반주와 박자 안 어긋나게 앞은 조용히만
                        }, false, true);
                        from = 0; break;
                    }
                default: return;
            }
            if (ok && chkAutoPlay.Checked) { wave.Cursor0 = from; Play(); }
        }

        // ───── 🎨 느낌별 음색 ─────
        TabPage VibePage()
        {
            var pg = Page("🎨 느낌별 음색");
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 2, 6, 0) };
            var sl = Slider(10, 150, 70, 200, v => v + "%", out tbVibe);
            var bRe = Btn("🔁 이 세기로 다시 입히기", async (s, e) => { if (lastVibe < 0) { Msg("먼저 느낌을 하나 고르세요."); return; } await ApplyVibe(lastVibe, true); });
            bar.Controls.AddRange(new Control[] { L("세기", true), sl, bRe });
            lblVibe = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 40, Padding = new Padding(8, 2, 8, 0), Font = FS, ForeColor = Navy,
                Text = "분위기를 누르면 그 느낌의 소리(EQ·배음·압축·울림·떨림)를 바로 입혀요. 특정 가수 목소리를 흉내 내는 기능은 아니에요. 단추에 마우스를 올리면 쓰는 효과가 나와요." };
            var g = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(4) };
            for (int i = 0; i < Extras.Vibes.Length; i++)
            {
                int k = i; var v = Extras.Vibes[i];
                var b = Btn(v.Name, async (s, e) => await ApplyVibe(k, false), null, 190);
                b.AutoSize = false; b.Size = new Size(250, 40); b.Font = FB; b.UseMnemonic = false; Tip(b, "어울려요: " + v.Fit + "  ·  쓰는 효과: " + v.Fx + "  (추천 세기 " + v.Rec + "%)");
                g.Controls.Add(b);
            }
            pg.Controls.Add(g); pg.Controls.Add(lblVibe); pg.Controls.Add(bar); return pg;
        }

        async Task ApplyVibe(int i, bool again)
        {
            if (vocal.Length == 0) { Msg("먼저 [● 녹음]을 하거나 [열기]로 노래 파일을 넣으세요."); return; }
            if (!again && i != lastVibe) tbVibe.Value = Extras.Vibes[i].Rec;
            if (again && lastWasVibe && undo.Count > 0) { vocal = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); redo.Clear(); }
            var v = Extras.Vibes[i]; int amt = tbVibe.Value, from = wave.HasSel ? wave.SelStart : 0;
            lblVibe.Text = $"{v.Name} · 세기 {amt}% (추천 {v.Rec}%) · 어울려요: {v.Fit}\n쓰는 효과: {v.Fx}";
            bool ok = await DoEdit($"{v.Name} {amt}%", x => Extras.Vibe(x, i, amt), true);
            lastVibe = i; lastWasVibe = ok;
            if (ok && chkAutoPlay.Checked) { wave.Cursor0 = from; Play(); }
        }
    }

    /// <summary>노래방 가사 칸: 지금 줄 크게, 부른 글자는 민트색</summary>
    class KaraokeView : Control
    {
        List<Singer.Line> lines = new List<Singer.Line>(); List<string> stat = new List<string>(); string note = "";
        public double Time { get; private set; } = -1; int cur = -1; public bool Hold;
        static readonly Color Bg = Color.FromArgb(0x0F, 0x1B, 0x31), Mint = Color.FromArgb(0x64, 0xE2, 0xC8), Dim = Color.FromArgb(0x8F, 0xA0, 0xBB);
        readonly Font fBig = new Font("Malgun Gothic", 17f, FontStyle.Bold), fMid = new Font("Malgun Gothic", 12.5f), fSmall = new Font("Malgun Gothic", 9f);
        public KaraokeView() { DoubleBuffered = true; BackColor = Bg; }
        public void SetLines(List<Singer.Line> ls, string n) { lines = ls; stat = new List<string>(); note = n; cur = -1; Invalidate(); }
        public void SetStatic(List<string> ls, string n) { lines = new List<Singer.Line>(); stat = ls; note = n; cur = -1; Invalidate(); }
        public int CurrentLine => cur;
        public void SetTime(double t)
        {
            Time = t; int c = -1;
            if (t >= 0) { for (int i = 0; i < lines.Count; i++) if (t >= lines[i].T0 - 0.8) c = i; if (c >= 0 && t > lines[c].T2) c = -1; }
            cur = c; Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var bm = new SolidBrush(Mint)) g.DrawString("♪ 부를 가사   " + note, fSmall, bm, 10, 4);
            if (lines.Count == 0)
            {
                float y0 = 24; using (var w = new SolidBrush(Color.White))
                    foreach (var s in stat.Take(4)) { g.DrawString(s, fMid, w, 12, y0); y0 += 24; }
                return;
            }
            int c = cur >= 0 ? cur : Math.Max(0, Math.Min(lines.Count - 1, Time < 0 ? 0 : lines.FindIndex(l => l.T0 > Time)));
            if (c < 0) c = 0;
            float y = 20;
            if (c > 0) using (var b = new SolidBrush(Dim)) { g.DrawString(lines[c - 1].Text, fMid, b, 12, y); }
            y += 22;
            var L = lines[c]; float x = 12;
            using (var on = new SolidBrush(Mint)) using (var off = new SolidBrush(cur >= 0 ? Color.White : Color.FromArgb(0xC9, 0xD4, 0xE6)))
            {
                int k = 0; var fmt = StringFormat.GenericTypographic;
                foreach (char ch in L.Text)
                {
                    string s = ch.ToString(); bool syl = (ch >= 0xAC00 && ch <= 0xD7A3) || char.IsLetterOrDigit(ch);
                    bool sung = syl && cur >= 0 && k < L.Notes.Count && Time >= L.Notes[k];
                    float w = ch == ' ' ? 8 : g.MeasureString(s, fBig, 100, fmt).Width;
                    g.DrawString(s, fBig, sung ? on : off, x, y, fmt); x += w; if (syl) k++;
                }
                using (var sb = new SolidBrush(Mint)) g.DrawString(L.Sec, fSmall, sb, Width - 60, y + 8);
            }
            y += 33;
            if (c + 1 < lines.Count) using (var b = new SolidBrush(Dim)) g.DrawString(lines[c + 1].Text, fMid, b, 12, y);
        }
    }
}
