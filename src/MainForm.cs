using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Dandi
{
    partial class MainForm : Form
    {
        static readonly Color Navy = Color.FromArgb(0x16, 0x28, 0x48), Mint = Color.FromArgb(0x64, 0xE2, 0xC8), Blue = Color.FromArgb(0x26, 0x71, 0xD9),
            Soft = Color.FromArgb(0xF3, 0xF6, 0xFA), Gray = Color.FromArgb(0x5B, 0x67, 0x7A), Red = Color.FromArgb(0xD9, 0x3A, 0x3A);
        readonly Font F = new Font("Malgun Gothic", 10f), FB = new Font("Malgun Gothic", 10f, FontStyle.Bold), FS = new Font("Malgun Gothic", 9f), FMono = new Font("GulimChe", 10.5f);
        const int SR = Wav.SR;

        // 상태
        float[] vocal = new float[0], fileBacking; string fileBackingName;
        readonly List<float[]> undo = new List<float[]>(), redo = new List<float[]>();
        PitchTrack track; Dsp.Analysis ana; Song song; float[] songFull, songBack;
        Recorder rec; readonly Player player = new Player(); int playBase = -1, playEnd = -1;
        bool busy; int analyzeVer;
        readonly string outDir, settingsFile;
        DeviceWatcher devWatch; List<DeviceWatcher.Dev> devs = new List<DeviceWatcher.Dev>();
        Timer devTimer, bannerTimer; Label banner;
        readonly ToolTip tips = new ToolTip { AutoPopDelay = 20000, InitialDelay = 300, ReshowDelay = 100 };

        // 화면
        TabControl tabs, editTabs; WaveView wave; Timer tick;
        Label status, hint, lblTime, lblSel, lblTuneResult, lblTimeResult, packDesc, genreHelp, lblClaudeL, lblClaudeC;
        ProgressBar level;
        ComboBox cboMic, cboBacking, cboKey, cboScale, cboGrid, cboTone, cboLowCut, cboPack, cboLMood, cboLGenre, cboLStruct, cboGenre, cboMood, cboCKey, cboMode, cboVoice, cboLen;
        CheckBox chkWithBacking, chkPitch, chkVib, chkEq, chkComp, chkDeess, chkRev, chkDelay, chkDouble, chkRhyme, chkUseLyrics, chkMyRange;
        Button btnRec, btnStopRec, btnPlay, btnStop;
        RichTextBox advice;
        TrackBar tbStrength, tbSpeed, tbQ;
        NumericUpDown numSemi, numFormant, numBpm, numSpeed, numNudge, numLow, numMid, numHigh, numAir, numComp, numDeess, numRoom, numRevMix, numDelayMs, numDelayFb, numDelayMix, numDouble, numGate, numPeak, numGain, numFade, numCBpm;
        TextBox txtKeywords, txtLyrics, txtExtra, txtCount, txtIdea, txtChords, txtChart;
        int lyricSeed = 1, songSeed = 1;

        public MainForm()
        {
            Text = "단디 노래만들기 v" + Program.Version + " · 무료 · 만든이 단디";
            Font = F; BackColor = Color.White; Size = new Size(1280, Math.Max(860, Math.Min(980, Screen.PrimaryScreen.WorkingArea.Height))); MinimumSize = new Size(1080, 760);
            StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var claudeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "클로드");
            outDir = Directory.Exists(claudeDir) ? Path.Combine(claudeDir, "제작물", "노래") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "단디노래만들기");
            settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DandiSong", "settings.txt");
            Build();
            LoadSettings(); KaraokeRefresh();
            tick = new Timer { Interval = 40 }; tick.Tick += (s, e) => OnTick(); tick.Start();
            InitDevices();
            FormClosing += (s, e) => { try { rec?.Stop(); player.Stop(); devWatch?.Dispose(); if (ShowInTaskbar) SaveSettings(); } catch { } };
            void Drop(Control c)
            {
                if (c is TextBox) return; // 글 칸은 글 끌어놓기 그대로
                c.AllowDrop = true;
                c.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
                c.DragDrop += async (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && f.Length > 0) { tabs.SelectedIndex = 0; await OpenSong(f[0]); } };
                foreach (Control k in c.Controls) Drop(k);
            }
            Drop(this);
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.Z) { Undo(); e.Handled = true; }
                else if (e.Control && e.KeyCode == Keys.Y) { Redo(); e.Handled = true; }
                else if (e.KeyCode == Keys.Space && tabs.SelectedIndex == 0 && !(ActiveControl is TextBox)) { if (player.Playing) StopPlay(); else Play(); e.Handled = true; e.SuppressKeyPress = true; }
            };
        }

        // ───────────────────────── 화면 만들기 ─────────────────────────
        void Build()
        {
            var head = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = Navy };
            var logo = new PictureBox { Size = new Size(54, 54), Location = new Point(14, 10), SizeMode = PictureBoxSizeMode.Zoom };
            try { using (var st = typeof(Program).Assembly.GetManifestResourceStream("logo.png")) if (st != null) logo.Image = Image.FromStream(st); } catch { }
            head.Controls.Add(logo);
            head.Controls.Add(new Label { Text = "단디 노래만들기", ForeColor = Color.White, Font = new Font("Malgun Gothic", 17f, FontStyle.Bold), AutoSize = true, Location = new Point(78, 6) });
            head.Controls.Add(new Label { Text = "무료 · 만든이 단디   |   노래를 녹음하고 음정·박자·음색을 다듬고, 작사·작곡까지 한 곳에서", ForeColor = Mint, Font = new Font("Malgun Gothic", 10f, FontStyle.Bold), AutoSize = true, Location = new Point(80, 44) });

            var foot = new Panel { Dock = DockStyle.Bottom, Height = 58, BackColor = Soft, Padding = new Padding(12, 4, 12, 4) };
            hint = new Label { Dock = DockStyle.Bottom, Height = 24, ForeColor = Blue, Font = FS, Text = "💡 버튼이나 칸 위에 마우스를 올리면 여기에 쉬운 설명이 나옵니다." };
            status = new Label { Dock = DockStyle.Fill, ForeColor = Navy, Font = FB, Text = "준비됐습니다. 처음이면 맨 오른쪽 [처음 쓰는 법] 탭을 먼저 보세요." };
            foot.Controls.Add(status); foot.Controls.Add(hint);

            tabs = new TabControl { Dock = DockStyle.Fill, Font = new Font("Malgun Gothic", 11f, FontStyle.Bold), Padding = new Point(18, 6) };
            tabs.TabPages.Add(EditTab()); tabs.TabPages.Add(LyricTab()); tabs.TabPages.Add(ComposeTab()); tabs.TabPages.Add(ReviewTab()); tabs.TabPages.Add(GuideTab());
            banner = new Label { Dock = DockStyle.Top, Height = 34, Font = new Font("Malgun Gothic", 10.5f, FontStyle.Bold), ForeColor = Navy, BackColor = Color.FromArgb(0xD8, 0xF7, 0xF0), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(14, 0, 0, 0), Visible = false, Cursor = Cursors.Hand };
            banner.Click += (s, e) => banner.Visible = false;
            Tip(banner, "마이크·헤드셋을 꽂거나 빼면 여기에 알려 줍니다. 누르면 닫혀요.");
            Controls.Add(tabs); Controls.Add(banner); Controls.Add(foot); Controls.Add(head);
        }

        Button Btn(string t, EventHandler h, Color? bg = null, int w = 0)
        {
            var b = new Button { Text = t, AutoSize = true, MinimumSize = new Size(w > 0 ? w : 90, 36), Margin = new Padding(3), Font = FB, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = Color.FromArgb(0xC5, 0xD0, 0xE0);
            if (bg != null) { b.BackColor = bg.Value; b.ForeColor = Color.White; b.FlatAppearance.BorderColor = bg.Value; } else b.BackColor = Color.White;
            b.Click += h; return b;
        }
        void Tip(Control c, string t) { tips.SetToolTip(c, t); c.MouseEnter += (s, e) => hint.Text = "💡 " + t; }
        Label L(string t, bool bold = false, Color? c = null) => new Label { Text = t, AutoSize = true, Font = bold ? FB : F, ForeColor = c ?? Color.Black, Margin = new Padding(3, 9, 3, 3) };
        Label Note(string t) => new Label { Text = t, AutoSize = true, Font = FS, ForeColor = Gray, Margin = new Padding(6, 9, 3, 3), MaximumSize = new Size(560, 0) };
        ComboBox Combo(int w, params string[] items) { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = w, Margin = new Padding(3, 5, 3, 3) }; c.Items.AddRange(items); if (items.Length > 0) c.SelectedIndex = 0; return c; }
        NumericUpDown Num(decimal min, decimal max, decimal val, int dec = 0, decimal inc = 1, int w = 76) => new NumericUpDown { Minimum = min, Maximum = max, Value = val, DecimalPlaces = dec, Increment = inc, Width = w, Margin = new Padding(3, 5, 3, 3), TextAlign = HorizontalAlignment.Right };
        FlowLayoutPanel Flow(params Control[] cs) { var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) }; f.Controls.AddRange(cs); return f; }

        TableLayoutPanel Grid()
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(8, 6, 8, 4) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return t;
        }
        void Row(TableLayoutPanel t, string label, Control c, string note, string tip = null)
        {
            int r = t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var l = L(label, true); t.Controls.Add(l, 0, r); t.Controls.Add(c, 1, r);
            if (note != null) t.Controls.Add(Note(note), 2, r);
            if (tip != null) { Tip(l, tip); Tip(c, tip); foreach (Control cc in c.Controls) Tip(cc, tip); }
        }
        FlowLayoutPanel Slider(int min, int max, int val, int w, Func<int, string> fmt, out TrackBar tb)
        {
            var t = new TrackBar { Minimum = min, Maximum = max, Value = val, Width = w, TickStyle = TickStyle.None, AutoSize = false, Height = 30, Margin = new Padding(3, 4, 0, 0) };
            var lb = new Label { Text = fmt(val), AutoSize = true, Margin = new Padding(2, 9, 3, 3), Font = FB, ForeColor = Blue };
            t.ValueChanged += (s, e) => lb.Text = fmt(t.Value); tb = t;
            return Flow(t, lb);
        }
        TabPage Page(string t) => new TabPage(t) { BackColor = Color.White, Font = F, Padding = new Padding(6) };
        Panel ScrollWrap(Control inner) { var p = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White }; p.Controls.Add(inner); return p; }

        // ───── ① 녹음·편집 탭 ─────
        TabPage EditTab()
        {
            var pg = Page("🎤 녹음 · 편집");
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 4, 4, 0), BackColor = Soft };
            btnRec = Btn("● 녹음", (s, e) => StartRec(), Red, 96); Tip(btnRec, "누르면 바로 녹음이 시작됩니다. 반주를 골라 두면 반주가 나오면서 녹음돼요. 반주가 마이크로 새지 않게 이어폰을 끼세요.");
            btnStopRec = Btn("■ 녹음 멈춤", (s, e) => StopRec(), null, 110); btnStopRec.Enabled = false; Tip(btnStopRec, "노래를 다 불렀으면 누르세요. 녹음은 '제작물\\노래' 폴더에도 자동으로 저장됩니다.");
            btnPlay = Btn("▶ 듣기", (s, e) => Play(), Blue, 90); Tip(btnPlay, "녹음을 들어 봅니다. 구간을 골랐으면 그 구간만, 아니면 표시한 자리부터 들려줘요. (스페이스바도 됨)");
            btnStop = Btn("⏸ 정지", (s, e) => StopPlay()); Tip(btnStop, "듣기를 멈춥니다.");
            var bOpen = Btn("📂 노래 파일 올리기", async (s, e) => await OpenSong(), Color.FromArgb(0x0E, 0x8A, 0x74), 170); Tip(bOpen, "폰이나 PC에 저장해 둔 내 노래(mp3·m4a·wav 등)를 불러와 음정·박자·음색·한 번 누르기·느낌별 음색으로 다듬어요. 파일을 이 창에 끌어다 놓아도 돼요.");
            var bSave = Btn("저장", (s, e) => SaveVocal(false)); Tip(bSave, "다듬은 목소리만 WAV 파일로 저장합니다.");
            var bSaveMix = Btn("반주랑 합쳐 저장", (s, e) => SaveVocal(true), Navy); Tip(bSaveMix, "목소리와 반주를 합쳐 완성곡 WAV로 저장합니다.");
            var bUndo = Btn("↶ 되돌리기", (s, e) => Undo()); Tip(bUndo, "방금 한 편집을 취소합니다 (Ctrl+Z). 20번까지 됩니다.");
            var bRedo = Btn("↷ 다시", (s, e) => Redo()); Tip(bRedo, "되돌린 것을 다시 합니다 (Ctrl+Y).");
            bar.Controls.AddRange(new Control[] { btnRec, btnStopRec, btnPlay, btnStop, bOpen, bSave, bSaveMix, bUndo, bRedo });

            var bar2 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 0, 4, 4), BackColor = Soft };
            cboMic = Combo(230); try { foreach (var d in WinMM.InputDevices()) cboMic.Items.Add(d); } catch { }
            if (cboMic.Items.Count == 0) cboMic.Items.Add("(마이크 없음)"); cboMic.SelectedIndex = 0;
            Tip(cboMic, "녹음할 마이크를 고릅니다. 헤드셋 마이크나 USB 마이크가 있으면 그걸 고르세요.");
            cboBacking = Combo(250, "반주 없이 (목소리만)", "작곡 반주 + AI 가이드", "작곡 탭 반주만", "메트로놈 (박자 소리)", "파일에서 반주 열기…");
            cboBacking.SelectedIndexChanged += (s, e) => { if (cboBacking.SelectedIndex == 4 && fileBacking == null) PickBackingFile(); UpdateGrid(); };
            Tip(cboBacking, "녹음할 때 같이 틀 소리입니다. 작곡 탭에서 반주를 만들면 여기서 고를 수 있어요. 가이드 멜로디는 따라 부를 음을 피리 소리로 알려 줍니다.");
            chkWithBacking = new CheckBox { Text = "들을 때 반주도 같이", AutoSize = true, Checked = true, Margin = new Padding(8, 9, 3, 3) };
            Tip(chkWithBacking, "켜면 [듣기] 때 반주와 섞어서 들려줍니다.");
            chkPitch = new CheckBox { Text = "음 높이 선 보기", AutoSize = true, Checked = true, Margin = new Padding(8, 9, 3, 3) };
            chkPitch.CheckedChanged += (s, e) => { wave.ShowPitch = chkPitch.Checked; wave.Invalidate(); };
            Tip(chkPitch, "노란 선이 내가 부른 음 높이입니다. 선이 가로줄(음 이름)에 붙어 있을수록 음정이 정확해요.");
            level = new ProgressBar { Width = 120, Height = 18, Margin = new Padding(8, 10, 3, 3), Maximum = 100 }; Tip(level, "마이크 소리 크기. 크게 부를 때 3/4쯤 오면 딱 좋아요. 끝까지 차면 너무 큽니다.");
            lblTime = L("0:00.0", true, Navy);
            bar2.Controls.AddRange(new Control[] { L("마이크"), cboMic, L("녹음 때 반주"), cboBacking, chkWithBacking, chkPitch, L("입력"), level, lblTime });

            var bar3 = GuideBar();
            kv = new KaraokeView { Dock = DockStyle.Top, Height = 104 }; Tip(kv, "작사한 가사가 보입니다. 작곡한 반주로 녹음하거나 AI 가이드를 틀면 노래방처럼 지금 부를 줄·글자가 밝아져요.");
            wave = new WaveView { Dock = DockStyle.Top, Height = 170 };
            wave.SelectionChanged += UpdateSel;
            Tip(wave, "마우스로 끌어서 고친 구간을 고르세요. 고르지 않으면 전체에 적용됩니다. 휠로 확대·축소, 클릭한 자리부터 듣기.");
            var selBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 2, 4, 2) };
            lblSel = L("편집 범위: 전체", true, Blue);
            var bAll = Btn("전체 선택", (s, e) => { if (vocal.Length > 0) wave.SetSel(0, vocal.Length); }); var bNone = Btn("선택 풀기 (전체에 적용)", (s, e) => wave.ClearSel());
            var bZoom = Btn("고른 곳 확대", (s, e) => wave.ZoomSel()); var bZoomAll = Btn("전체 보기", (s, e) => wave.ZoomAll());
            selBar.Controls.AddRange(new Control[] { lblSel, bAll, bNone, bZoom, bZoomAll });

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterDistance = 760, FixedPanel = FixedPanel.Panel2, BackColor = Color.White };
            editTabs = new TabControl { Dock = DockStyle.Fill, Font = FB };
            editTabs.TabPages.Add(QuickPage()); editTabs.TabPages.Add(VibePage()); editTabs.TabPages.Add(TunePage()); editTabs.TabPages.Add(TimePage()); editTabs.TabPages.Add(TonePage()); editTabs.TabPages.Add(CleanPage()); editTabs.TabPages.Add(PackPage());
            split.Panel1.Controls.Add(editTabs);
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 4, 4) };
            advice = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Soft, BorderStyle = BorderStyle.None, Font = F, Text = "여기에 내 녹음 분석과 추천 설정이 나옵니다.\n\n녹음하거나 파일을 열면 자동으로 분석해요." };
            var aBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            var bAna = Btn("내 녹음 분석 · 추천", async (s, e) => await AnalyzeNow(true), Blue); Tip(bAna, "녹음의 키·음정 정확도·박자·잡음·크기를 살펴보고 추천 설정을 칸에 넣어 줍니다.");
            var bAuto = Btn("추천대로 한 번에 다듬기", async (s, e) => await AutoFix(), Navy); Tip(bAuto, "잡음 줄이기 → 음정 보정 → 음색 → 소리 크기 맞추기를 추천값으로 차례대로 합니다. 마음에 안 들면 되돌리기.");
            aBar.Controls.AddRange(new Control[] { bAna, bAuto });
            right.Controls.Add(advice); right.Controls.Add(aBar);
            split.Panel2.Controls.Add(right);
            pg.Controls.Add(split); pg.Controls.Add(selBar); pg.Controls.Add(wave); pg.Controls.Add(kv); pg.Controls.Add(bar3); pg.Controls.Add(bar2); pg.Controls.Add(bar);
            pg.Layout += (s, e) => { try { split.SplitterDistance = Math.Max(500, split.Width - 350); } catch { } };
            return pg;
        }

        TabPage TunePage()
        {
            var pg = Page("① 음정 보정"); var t = Grid();
            cboKey = Combo(200, new[] { "자동 (내 노래에서 찾기)" }.Concat(Dsp.NoteNames).ToArray());
            cboScale = Combo(200, "자동", "장조 (밝은 음계)", "단조 (어두운 음계)", "모든 반음 (키 몰라도 됨)");
            Row(t, "노래 키", Flow(cboKey, cboScale), "모르면 '자동'. 반주와 키가 같아야 해요.", "키 = 노래의 기본 음. 자동으로 두면 내 노래에서 가장 맞는 키를 찾습니다. 작곡 탭 반주로 불렀으면 그 키로 맞춰져요.");
            Row(t, "보정 세기", Slider(0, 100, 70, 230, v => v + "%", out tbStrength), "추천 60~80%. 100%면 음이 딱 맞지만 덜 사람 같아요.", "음을 얼마나 정확한 음으로 끌어당길지. 너무 세면 기계 같은 소리가 납니다.");
            Row(t, "바뀌는 빠르기", Slider(0, 200, 40, 230, v => v == 0 ? "0 (로봇)" : v + "ms", out tbSpeed), "추천 30~60ms(자연스럽게). 0이면 오토튠 '로봇' 효과.", "음이 틀렸을 때 맞는 음으로 얼마나 빨리 옮길지(리튠 속도). 발라드는 느리게(60~100), 랩·댄스 효과는 0~10.");
            chkVib = new CheckBox { Text = "떨림(비브라토) 살리기", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            Row(t, "떨림", chkVib, "켜 두면 노래 끝을 떠는 맛이 그대로 남아요.", "끄면 떨림까지 평평하게 펴집니다(로봇 효과에 씀).");
            var bTune = Btn("음정 보정 적용", async (s, e) => await DoTune(), Navy, 150);
            lblTuneResult = L("", true, Blue);
            Row(t, "", Flow(bTune, lblTuneResult), null);
            numSemi = Num(-12, 12, 0, 1, 0.5m); numFormant = Num(-6, 6, 0, 1, 0.5m);
            Row(t, "음 높이 바꾸기", Flow(L("반음"), numSemi, L("목소리 톤"), numFormant, Btn("적용", async (s, e) => await DoTranspose())), "반음 +2 = 한 음 위로. 톤 +는 가늘게, −는 굵게.",
                "노래 전체(또는 고른 곳)를 키 올리기/내리기 합니다. '목소리 톤'은 음은 그대로 두고 목소리 느낌만 굵게/가늘게(포먼트).");
            pg.Controls.Add(ScrollWrap(t)); return pg;
        }

        TabPage TimePage()
        {
            var pg = Page("② 박자 맞추기"); var t = Grid();
            numBpm = Num(40, 220, 90, 1, 0.5m);
            numBpm.ValueChanged += (s, e) => UpdateGrid();
            Row(t, "빠르기(BPM)", numBpm, "1분에 박자가 몇 번인지. 반주로 불렀으면 반주 빠르기 그대로.", "BPM = 1분에 몇 박. 분석하면 내 노래 빠르기를 짐작해 넣어 줍니다. 위쪽 파형에 민트색 박자 눈금이 보여요.");
            cboGrid = Combo(220, "8분음표 (반 박) · 추천", "4분음표 (한 박)", "16분음표 (반의 반 박)");
            Row(t, "박자 칸", cboGrid, "노래 음이 붙을 칸의 촘촘함. 보통 8분음표.", "음 시작을 어느 칸에 맞출지. 빠른 랩은 16분음표, 느린 노래는 8분음표.");
            Row(t, "맞추는 세기", Slider(0, 100, 60, 230, v => v + "%", out tbQ), "추천 50~70%. 100%면 딱딱 맞지만 기계 같아요.", "음 시작점을 박자 칸 쪽으로 얼마나 옮길지.");
            var bQ = Btn("박자 맞추기 적용", async (s, e) => await DoQuantize(), Navy, 150);
            lblTimeResult = L("", true, Blue);
            Row(t, "", Flow(bQ, lblTimeResult), null);
            numSpeed = Num(50, 200, 100, 0, 1);
            Row(t, "속도 바꾸기", Flow(numSpeed, L("%"), Btn("적용", async (s, e) => await DoSpeed())), "음 높이는 그대로, 빠르기만. 110% = 10% 빠르게.", "노래를 빠르게/느리게. 음 높이는 안 바뀝니다.");
            numNudge = Num(-1000, 1000, 0, 0, 10);
            Row(t, "반주와 맞추기", Flow(numNudge, L("ms"), Btn("앞뒤로 밀기", async (s, e) => await DoNudge())), "목소리가 반주보다 늦게 들리면 −(앞으로), 빠르면 +.",
                "녹음 장비 때문에 목소리가 반주보다 조금 늦게 녹음될 수 있어요. 보통 −50 ~ −150ms를 넣으면 맞습니다. 항상 전체에 적용.");
            pg.Controls.Add(ScrollWrap(t)); return pg;
        }

        static readonly string[] TonePresets = { "직접 정하기", "자연스럽게 (추천)", "발라드 감성", "밝은 팝", "트로트 맛", "랩 · 힙합 또렷", "라디오 (옛날 소리)", "넓은 공연장" };

        TabPage TonePage()
        {
            var pg = Page("③ 음색"); var t = Grid();
            cboTone = Combo(220, TonePresets); cboTone.SelectedIndexChanged += (s, e) => SetTonePreset(cboTone.SelectedIndex);
            Row(t, "추천 묶음", cboTone, "고르면 아래 칸이 알맞게 채워집니다.", "장르에 맞는 음색 설정을 한 번에 채웁니다. 채운 뒤 숫자를 조금씩 바꿔 봐도 돼요.");
            chkEq = new CheckBox { Text = "음질 조절(EQ)", AutoSize = true, Checked = true, Margin = new Padding(3, 8, 3, 3) };
            cboLowCut = Combo(110, "끔", "80Hz", "120Hz"); cboLowCut.SelectedIndex = 1;
            numLow = Num(-12, 12, 0, 1, 0.5m, 60); numMid = Num(-12, 12, 0, 1, 0.5m, 60); numHigh = Num(-12, 12, 2, 1, 0.5m, 60); numAir = Num(-12, 12, 1.5m, 1, 0.5m, 60);
            Row(t, "", chkEq, "저음 자르기: 웅웅·바람 소리 없애기(80Hz 추천).", "EQ = 소리의 낮은/중간/높은 부분 크기를 따로 조절하는 것.");
            Row(t, "  저음 자르기", cboLowCut, null, "마이크에 들어간 바람·책상 울림 같은 낮은 잡음을 없앱니다. 목소리에는 거의 영향 없음.");
            Row(t, "  저음 · 중음", Flow(numLow, L("dB"), numMid, L("dB")), "저음 +: 따뜻하고 굵게 / 중음 −: 답답함 줄이기", "저음(200Hz 근처)과 중음(1.5kHz 근처)을 키우거나(+) 줄입니다(−).");
            Row(t, "  고음 · 공기감", Flow(numHigh, L("dB"), numAir, L("dB")), "고음 +: 또렷하게 / 공기감 +: 숨결이 반짝이게", "고음(5kHz~)과 아주 높은 공기감(12kHz~). 너무 올리면 'ㅅ' 소리가 따가워요.");
            chkComp = new CheckBox { Text = "소리 고르게(컴프레서)", AutoSize = true, Checked = true, Margin = new Padding(3, 8, 3, 3) }; numComp = Num(0, 100, 45, 0, 5, 60);
            Row(t, "", Flow(chkComp, numComp, L("%")), "큰 소리는 줄이고 작은 소리는 살려 고르게. 추천 30~60%.", "컴프레서 = 소리 크기 차이를 줄여 주는 장치. 노래가 또렷하고 앞에 나와 들려요.");
            chkDeess = new CheckBox { Text = "'ㅅ·ㅊ' 따가움 줄이기", AutoSize = true, Checked = true, Margin = new Padding(3, 8, 3, 3) }; numDeess = Num(0, 12, 5, 0, 1, 60);
            Row(t, "", Flow(chkDeess, numDeess, L("dB")), "치찰음 줄이기. 추천 4~6dB.", "디에서 = 'ㅅ, ㅊ, ㅆ' 소리가 귀를 찌를 때 그 부분만 낮춥니다.");
            chkDouble = new CheckBox { Text = "두껍게(더블링)", AutoSize = true, Margin = new Padding(3, 8, 3, 3) }; numDouble = Num(0, 100, 30, 0, 5, 60);
            Row(t, "", Flow(chkDouble, numDouble, L("%")), "두 번 겹쳐 부른 것처럼. 후렴에만 쓰면 좋아요.", "목소리를 살짝 어긋나게 겹쳐 꽉 찬 느낌을 냅니다. 후렴 구간만 골라서 적용해 보세요.");
            chkDelay = new CheckBox { Text = "메아리(딜레이)", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            numDelayMs = Num(20, 1500, 330, 0, 10, 70); numDelayFb = Num(0, 90, 30, 0, 5, 56); numDelayMix = Num(0, 100, 25, 0, 5, 56);
            var bSync = Btn("박자에 맞춤", (s, e) => numDelayMs.Value = (decimal)Math.Round(60000.0 / (double)numBpm.Value / 2));
            Row(t, "", Flow(chkDelay, numDelayMs, L("ms"), bSync), "메아리 간격. [박자에 맞춤] = 반 박 간격.", "소리가 '야호~' 하고 되돌아오는 효과. [박자에 맞춤]을 누르면 반 박 간격으로 맞춰져요.");
            Row(t, "  메아리 반복 · 양", Flow(numDelayFb, L("%"), numDelayMix, L("%")), "반복이 크면 여러 번 되돌아와요. 양 15~25% 추천.", "반복 = 메아리가 몇 번 되돌아오는지, 양 = 메아리 소리 크기.");
            chkRev = new CheckBox { Text = "울림(리버브)", AutoSize = true, Checked = true, Margin = new Padding(3, 8, 3, 3) }; numRoom = Num(0, 100, 45, 0, 5, 60); numRevMix = Num(0, 100, 20, 0, 5, 60);
            Row(t, "", Flow(chkRev, numRoom, L("% 크기"), numRevMix, L("% 양")), "방 안 → 공연장 같은 울림. 추천 양 15~25%.", "리버브 = 공간 울림. 많이 넣으면 노래가 멀리서 들려요.");
            var bTone = Btn("음색 적용", async (s, e) => await DoTone(), Navy, 150);
            Row(t, "", bTone, "체크한 것만 위에서부터 차례대로 적용됩니다.");
            pg.Controls.Add(ScrollWrap(t)); return pg;
        }

        TabPage CleanPage()
        {
            var pg = Page("④ 정리"); var t = Grid();
            numGate = Num(-80, -10, -50, 0, 1, 70);
            Row(t, "잡음 줄이기", Flow(numGate, L("dB"), Btn("적용", async (s, e) => await DoEdit("잡음 줄이기", x => Dsp.Gate(x, (double)numGate.Value), true))),
                "노래 안 할 때 '쉬~' 소리를 줄여요. 분석하면 알맞은 값을 넣어 줌.", "이 값보다 작은 소리는 거의 안 들리게 낮춥니다(노이즈 게이트). 너무 높으면 노래 끝이 잘려요.");
            numPeak = Num(-12, 0, -1, 1, 0.5m, 70);
            Row(t, "소리 크기 맞추기", Flow(numPeak, L("dB"), Btn("적용", async (s, e) => await DoEdit("크기 맞추기", x => Dsp.Normalize(x, (double)numPeak.Value), true))),
                "가장 큰 소리를 이 크기로. 추천 −1dB.", "녹음이 작게 됐을 때 깨지지 않을 만큼 크게 키웁니다.");
            numGain = Num(-24, 24, 3, 1, 0.5m, 70);
            Row(t, "볼륨 올리기/내리기", Flow(numGain, L("dB"), Btn("적용", async (s, e) => await DoEdit("볼륨", x => Dsp.Gain(x, (double)numGain.Value), true))), "+6dB = 약 2배 크게. 고른 구간만 하면 작게 부른 곳만 키울 수 있어요.", "dB가 6 오르면 소리가 약 두 배 커집니다.");
            numFade = Num(0, 10, 0.5m, 1, 0.1m, 70);
            Row(t, "부드럽게 시작·끝", Flow(numFade, L("초"), Btn("적용", async (s, e) => await DoEdit("페이드", x => Dsp.Fade(x, (double)numFade.Value, (double)numFade.Value), true))), "앞뒤를 서서히 커지고 작아지게(페이드).", "노래 시작과 끝이 '툭' 끊기지 않게 합니다.");
            Row(t, "구간 지우기", Btn("고른 구간 잘라내기", async (s, e) => await CutSel(false)), "기침·틀린 부분을 골라 없앱니다.", "파형에서 구간을 고른 뒤 누르세요.");
            Row(t, "구간만 남기기", Btn("고른 구간만 남기기", async (s, e) => await CutSel(true)), "앞뒤 쓸데없는 부분을 버리고 고른 곳만.", "녹음 앞뒤의 빈 곳을 없앨 때.");
            Row(t, "조용히 만들기", Btn("고른 구간 소리 없애기", async (s, e) => await DoEdit("무음", x => new float[x.Length], true)), "숨소리·잡음 구간을 0으로.", "구간 길이는 그대로 두고 소리만 없앱니다.");
            pg.Controls.Add(ScrollWrap(t)); return pg;
        }

        static readonly (string name, string desc)[] Packs =
        {
            ("자연스럽게 다듬기 (추천)", "잡음 줄이기 → 음정 보정(70%, 40ms, 떨림 살림) → 자연스러운 음색 → 크기 맞추기. 처음이면 이걸로."),
            ("발라드 감성", "음정 보정(65%, 70ms, 떨림 살림) → 따뜻한 저음 + 넉넉한 울림 → 크기 맞추기."),
            ("오토튠 효과 (로봇)", "음정 보정 100%, 바뀌는 빠르기 0 → 요즘 힙합·댄스의 '띠링' 하는 기계 목소리."),
            ("트로트 꺾기 살리기", "음정 보정 약하게(45%, 90ms)라 꺾는 맛은 살리고, 중음을 살짝 올려 앞으로 나오게."),
            ("랩 · 힙합 또렷", "박자 맞추기(16분음표 55%) → 고음 또렷 + 소리 고르게 강하게 → 울림 조금."),
            ("두껍고 웅장한 후렴", "후렴 구간을 골라 쓰세요: 음정 보정 → 더블링 → 큰 울림."),
        };

        TabPage PackPage()
        {
            var pg = Page("⑤ 한 번에"); var t = Grid();
            cboPack = Combo(260, Packs.Select(p => p.name).ToArray());
            packDesc = Note(Packs[0].desc); packDesc.MaximumSize = new Size(640, 0);
            cboPack.SelectedIndexChanged += (s, e) => packDesc.Text = Packs[cboPack.SelectedIndex].desc;
            Row(t, "묶음 고르기", cboPack, null, "여러 편집을 정해진 순서대로 한 번에 합니다. 결과가 마음에 안 들면 [되돌리기] 한 번이면 원래대로.");
            Row(t, "하는 일", packDesc, null);
            Row(t, "", Btn("묶음 적용", async (s, e) => await DoPack(cboPack.SelectedIndex), Navy, 150), "구간을 골랐으면 그 구간에만 적용돼요.");
            var tipBox = Note("편집 순서 팁\n1) 먼저 잡음 줄이기·자르기 (정리)\n2) 음정 보정 → 3) 박자 맞추기\n4) 음색 (EQ·컴프·울림은 맨 마지막에)\n5) 크기 맞추기로 마무리\n\n울림·메아리를 먼저 넣고 음정을 고치면 소리가 뭉개져요.");
            tipBox.MaximumSize = new Size(640, 0); tipBox.ForeColor = Navy; tipBox.Font = F;
            Row(t, "알아 두기", tipBox, null);
            pg.Controls.Add(ScrollWrap(t)); return pg;
        }

        // ───── ② 작사 탭 ─────
        TabPage LyricTab()
        {
            var pg = Page("✍ 작사"); var t = Grid(); t.Dock = DockStyle.Top;
            txtKeywords = new TextBox { Width = 420, Text = "바다, 첫사랑, 여름", Margin = new Padding(3, 5, 3, 3) };
            Row(t, "키워드", txtKeywords, "쉼표로 2~3개. 첫 키워드가 후렴에 들어가요.", "노래에 넣고 싶은 낱말. 예: '퇴근길, 엄마, 라면' 처럼 장면이 떠오르는 말이 좋아요.");
            cboLMood = Combo(110, Composer.Moods); cboLMood.SelectedItem = "설렘";
            cboLGenre = Combo(110, Composer.Genres);
            cboLStruct = Combo(330, Lyricist.Structures); cboLStruct.SelectedIndex = 1;
            Row(t, "분위기 · 장르", Flow(cboLMood, cboLGenre, cboLStruct), null, "분위기에 따라 쓰는 낱말(장면·느낌)이 바뀝니다. 구성은 노래 길이.");
            chkRhyme = new CheckBox { Text = "줄 끝 소리 맞추기(운)", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            Row(t, "", chkRhyme, "두 줄씩 끝소리를 맞춰 부르기 리듬이 좋아져요.", "예: '...불러 봐 / ...바라봐' 처럼 끝 모음을 맞춥니다.");
            var b1 = Btn("가사 만들기", (s, e) => MakeLyrics(false), Navy, 130);
            var b2 = Btn("다른 버전", (s, e) => MakeLyrics(true));
            var b3 = Btn("🤖 클로드로 더 좋게 쓰기", async (s, e) => await ClaudeLyrics(), Blue);
            Tip(b1, "키워드로 바로 가사를 만듭니다. 인터넷·돈 필요 없음."); Tip(b2, "같은 키워드로 다른 가사를 만듭니다.");
            Tip(b3, "이 PC에 로그인된 클로드(사장님 계정)가 더 자연스러운 가사를 씁니다. 따로 돈·키 없음. 30초~2분 걸려요.");
            Row(t, "", Flow(b1, b2, b3), null);
            txtExtra = new TextBox { Width = 520, Margin = new Padding(3, 5, 3, 3) };
            Row(t, "클로드에게 바람", txtExtra, "(선택) 예: 50대 부부 이야기로, 사투리 조금", "클로드로 쓸 때만 씁니다.");
            lblClaudeL = L("", true, Blue); Row(t, "", lblClaudeL, null);

            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 620 };
            txtLyrics = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Malgun Gothic", 12f), AcceptsReturn = true };
            txtLyrics.TextChanged += (s, e) => { txtCount.Text = Lyricist.CountReport(txtLyrics.Text).Replace("\n", "\r\n"); if (song == null) KaraokeRefresh(); };
            Tip(txtLyrics, "가사를 마음대로 고쳐 써도 됩니다. [1절] [후렴] 같은 대괄호 이름은 작곡할 때 구간 나누기에 써요.");
            var lp = new Panel { Dock = DockStyle.Fill }; lp.Controls.Add(txtLyrics);
            var lbar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
            lbar.Controls.Add(Btn("가사 저장(txt)", (s, e) => SaveText(txtLyrics.Text, "가사", "txt")));
            lbar.Controls.Add(Btn("이 가사로 작곡하러 가기 →", (s, e) => { chkUseLyrics.Checked = true; tabs.SelectedIndex = 2; }, Navy));
            lp.Controls.Add(lbar);
            split.Panel1.Controls.Add(lp);
            txtCount = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, Font = F, BackColor = Soft, BorderStyle = BorderStyle.None };
            var help = Note("줄마다 글자 수 = 부를 음 개수\n· 한 줄 8~13글자가 부르기 편해요\n· 후렴은 짧고 쉽게, 같은 말을 반복\n· 1절은 장면(언제·어디서), 후렴은 마음\n· 소리 내어 읽어 보고 걸리는 말은 바꾸기");
            help.Dock = DockStyle.Bottom; help.ForeColor = Navy; help.Font = F; help.MaximumSize = new Size(0, 0); help.AutoSize = false; help.Height = 120;
            split.Panel2.Controls.Add(txtCount); split.Panel2.Controls.Add(help);
            pg.Controls.Add(split); pg.Controls.Add(t);
            pg.Layout += (s, e) => { try { split.SplitterDistance = Math.Max(400, split.Width - 480); } catch { } };
            return pg;
        }

        // ───── ③ 작곡 탭 ─────
        TabPage ComposeTab()
        {
            var pg = Page("🎹 작곡"); var t = Grid();
            txtIdea = new TextBox { Width = 520, Text = "비 오는 날 혼자 걷는 잔잔한 발라드", Margin = new Padding(3, 5, 3, 3) };
            var bRead = Btn("아이디어 읽기", (s, e) => ReadIdea());
            var bAsk = Btn("🤖 클로드에게 묻기", async (s, e) => await ClaudeIdea(), Blue);
            Row(t, "아이디어", Flow(txtIdea, bRead, bAsk), null, "떠오르는 느낌을 한 줄로. [아이디어 읽기]는 낱말을 보고 장르·분위기를 골라 주고, 클로드는 코드 진행까지 골라 줍니다.");
            lblClaudeC = L("", true, Blue); Row(t, "", lblClaudeC, null);
            cboGenre = Combo(120, Composer.Genres); cboMood = Combo(100, Composer.Moods); cboMood.SelectedItem = "잔잔";
            genreHelp = Note(Composer.GenreHelp["발라드"]);
            cboGenre.SelectedIndexChanged += (s, e) => genreHelp.Text = Composer.GenreHelp[(string)cboGenre.SelectedItem];
            Row(t, "장르 · 분위기", Flow(cboGenre, cboMood, genreHelp), null, "장르는 반주 모양(드럼·악기), 분위기는 코드 진행(밝은/슬픈 화음)을 정합니다.");
            numCBpm = Num(0, 200, 0, 0, 1, 70);
            cboCKey = Combo(150, new[] { "자동" }.Concat(Dsp.NoteNames).ToArray()); cboMode = Combo(90, "자동", "장조", "단조");
            Row(t, "빠르기 · 키", Flow(numCBpm, L("BPM (0=추천)"), cboCKey, cboMode), null, "빠르기 0이면 장르 추천값. 키는 노래 높이: 높아서 힘들면 키를 낮추세요(예: C → A).");
            cboVoice = Combo(90, "남자", "여자"); cboLen = Combo(140, Composer.Lengths); cboLen.SelectedIndex = 1;
            chkMyRange = new CheckBox { Text = "내 녹음 음역에 맞추기", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
            Row(t, "목소리 · 길이", Flow(cboVoice, cboLen, chkMyRange), null, "멜로디를 부를 수 있는 높이로 만듭니다. 녹음이 있으면 내가 실제로 낸 가장 낮은~높은 음 안에서 만들어요.");
            txtChords = new TextBox { Width = 300, Margin = new Padding(3, 5, 3, 3) };
            chkUseLyrics = new CheckBox { Text = "작사 탭 가사에 멜로디 맞추기", AutoSize = true, Checked = true, Margin = new Padding(8, 8, 3, 3) };
            Row(t, "코드 직접 (선택)", Flow(txtChords, chkUseLyrics), null, "예: C G Am F. 비워 두면 분위기에 맞는 진행을 고릅니다. 가사를 맞추면 글자 하나에 음 하나씩 붙여요.");
            var bC = Btn("작곡하기", async (s, e) => await DoCompose(false), Navy, 120);
            var bC2 = Btn("다른 버전", async (s, e) => await DoCompose(true));
            var bP1 = Btn("▶ 반주+멜로디", (s, e) => PlaySong(true), Blue); var bP2 = Btn("▶ 반주만", (s, e) => PlaySong(false)); var bS = Btn("⏸ 정지", (s, e) => StopPlay());
            var bW = Btn("WAV 저장", (s, e) => SaveSong()); var bM = Btn("MIDI 저장", (s, e) => SaveMidi());
            var bGo = Btn("이 반주로 녹음하러 가기 →", (s, e) => { if (song == null) { Msg("먼저 [작곡하기]를 누르세요."); return; } cboBacking.SelectedIndex = 1; tabs.SelectedIndex = 0; UpdateGrid(); }, Red);
            Tip(bC, "고른 설정으로 반주와 멜로디를 만듭니다. 몇 초 걸려요."); Tip(bC2, "같은 설정으로 다른 멜로디·진행을 만듭니다.");
            Tip(bM, "MIDI는 악보 같은 파일이라 다른 음악 프로그램(무료 MuseScore 등)에서 악기·음을 고칠 수 있어요."); Tip(bGo, "녹음 탭으로 가서 이 반주를 틀고 노래를 녹음합니다.");
            Row(t, "", Flow(bC, bC2, bP1, bP2, bS, bW, bM, bGo), null);
            txtChart = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = FMono, BackColor = Soft, BorderStyle = BorderStyle.None,
                Text = "여기에 만든 노래의 코드표와 가사별 음 이름(도레미)이 나옵니다.\r\n\r\n순서: 아이디어 적기 → [아이디어 읽기] → [작곡하기] → [▶ 반주+멜로디]로 듣기 → 마음에 들 때까지 [다른 버전]\r\n→ [이 반주로 녹음하러 가기]" };
            pg.Controls.Add(txtChart); pg.Controls.Add(t);
            return pg;
        }

        // ───── ④ 처음 쓰는 법 ─────
        TabPage GuideTab()
        {
            var pg = Page("📘 처음 쓰는 법");
            var rt = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, Font = new Font("Malgun Gothic", 11f) };
            rt.Text =
"■ 노래 한 곡 만드는 순서 (처음이면 이대로)\n" +
"  1) [✍ 작사] 키워드 2~3개 → [가사 만들기]. 마음에 들 때까지 [다른 버전], 또는 [🤖 클로드로 더 좋게 쓰기]. 가사는 직접 고쳐도 돼요.\n" +
"  2) [🎹 작곡] 아이디어 한 줄 → [아이디어 읽기] → [작곡하기] → [▶ 반주+멜로디]로 듣기.\n" +
"  3) [이 반주로 녹음하러 가기] → 이어폰 끼고 [● 녹음] → 가이드 멜로디(피리 소리)를 따라 부르기 → [■ 녹음 멈춤].\n" +
"  4) [내 녹음 분석 · 추천] → 오른쪽 설명 읽기 → [추천대로 한 번에 다듬기].\n" +
"  5) 더 고치고 싶은 곳은 파형에서 마우스로 끌어 고른 뒤 ①~④ 편집. 잘못되면 [↶ 되돌리기].\n" +
"  6) [반주랑 합쳐 저장] → 완성곡 WAV.\n\n" +
"■ 🔎 클로드 점검 (v0.3.0)\n  · 가사·작곡·녹음을 다 만든 뒤 [🔎 클로드 점검] 탭 → [클로드 점검 시작]. 집 PC 클로드(내 계정)가 현업 작사가·작곡가·믹싱 엔지니어 눈으로 점수·먼저 고칠 3가지·고칠 곳을 알려 줘요(약 1~2분).\n  · 오른쪽 '고칠 곳'을 누르면 그 가사 줄·작곡 탭·편집 칸으로 바로 가요. 클로드가 없는 PC는 [점검 요청 복사] → 클로드 앱에 붙여 넣기.\n\n" + "■ 녹음 잘하는 법\n" +
"  · 이어폰을 끼세요. 스피커로 반주를 틀면 반주가 마이크에 같이 녹음돼요.\n" +
"  · 마이크와 입은 주먹 하나~두 개 거리. '입력' 막대가 크게 부를 때 3/4쯤이면 좋아요.\n" +
"  · 조용한 방에서, 에어컨·선풍기는 잠깐 끄기.\n" +
"  · 한 번에 다 부르기 어렵다면 여러 번 녹음해서 가장 좋은 것을 쓰세요(녹음마다 '제작물\\노래' 폴더에 자동 저장).\n" +
"  · 목소리가 반주보다 늦게 들리면 ② 박자 맞추기 → '반주와 맞추기'에 −80 정도 넣고 [앞뒤로 밀기].\n\n" +
"■ 쉬운 낱말 풀이\n" +
"  · 음정: 음의 높낮이가 맞는지.   · 박자: 소리가 제때 나오는지.   · 음색: 목소리의 느낌(밝다·따뜻하다·또렷하다).\n" +
"  · 키: 노래의 기본 음(도=C, 레=D…). 높아서 힘들면 키를 낮추면 돼요.\n" +
"  · 장조/단조: 장조는 밝은 느낌, 단조는 슬프거나 어두운 느낌.\n" +
"  · BPM: 1분에 박자가 몇 번인지. 70은 느린 발라드, 120은 신나는 댄스.\n" +
"  · 코드(화음): 반주에서 같이 울리는 음 묶음. C G Am F는 가장 많이 쓰는 진행 중 하나.\n" +
"  · 리튠 속도(바뀌는 빠르기): 틀린 음을 맞는 음으로 옮기는 빠르기. 0이면 '오토튠' 기계 목소리.\n" +
"  · 비브라토: 긴 음 끝에서 목소리를 떠는 것.\n" +
"  · EQ: 소리의 낮은·중간·높은 부분을 따로 키우고 줄이는 것.\n" +
"  · 컴프레서: 큰 소리와 작은 소리 차이를 줄여 고르게 들리게 하는 것.\n" +
"  · 리버브: 방·공연장 같은 울림.   · 딜레이: 메아리.   · 더블링: 두 번 겹쳐 부른 효과.\n" +
"  · 포먼트(목소리 톤): 음 높이는 그대로 두고 목소리를 굵게/가늘게.\n" +
"  · MIDI: 악보 같은 파일. 다른 음악 프로그램에서 열어 악기를 바꿀 수 있어요.\n\n" +
"■ 단축키\n  · 스페이스바: 듣기/정지    · Ctrl+Z: 되돌리기    · Ctrl+Y: 다시    · 마우스 휠: 파형 확대·축소\n\n" +
"■ 저장 위치\n  " + outDir + "\n\n" +
"■ v0.4.0 새 기능\n  · 🎤 AI 가수: 녹음 탭 'AI 목소리'에서 [AI 가수 · 여자/남자]를 고르고 [🤖 AI가 먼저 불러 주기]. 이 PC 그래픽카드로 ACE-Step(0.6B)이 가사를 진짜 가수처럼 불러요(1~2분, 같은 가사는 다음부터 바로).\n  · 빠르기·조·장르·분위기는 작곡 탭 그대로 쓰고, 노래 길이는 가사 길이에 맞춰 자동으로 늘려요. 멜로디는 AI가 새로 지어 부르니, 작곡한 멜로디를 그대로 익히려면 '사람 목소리'를 고르세요.\n  · AI 가수는 박자가 작곡과 달라 작곡 반주는 자동으로 꺼요(다시 켤 수 있음). 노래방 밝히기도 이때는 쉬어요.\n\n" +
"■ v0.3.0 새 기능\n  · 📂 노래 파일 올리기: 폰·PC에 저장한 내 노래(mp3·m4a·wav·aac·wma·flac)를 불러와 모든 편집 기능을 씁니다. 창에 끌어다 놓아도 돼요. 3~5분 긴 노래도 됩니다.\n" +
"  · AI 목소리 '사람 목소리(여자·남자)': 이 PC 그래픽카드로 Qwen 목소리가 가사를 읽고, 멜로디 음 높이·길이에 맞춰 노래로 바꿔요. 처음엔 1~2분, 같은 가사는 다음부터 바로. 모델이 없는 PC는 기계 목소리로 불러요.\n\n" +
"■ v0.2.0 새 기능\n  · 녹음 화면 위 가사 칸: 작사한 가사가 크게 보이고, 작곡한 반주로 부르면 노래방처럼 지금 줄·글자가 밝아져요.\n" +
"  · 🤖 AI가 먼저 불러 주기: 가사를 멜로디대로 AI가 먼저 불러 줘요. PC 안에서 만드는 '흥얼거리는 기계 목소리'라 음 높이·박자는 정확하지만 발음은 또렷하지 않아요.\n" +
"  · 같이 틀 소리: 반주·AI 가이드·멜로디·박자 소리를 녹음 중에도 켜고 끌 수 있어요('녹음 때 반주'를 '작곡 반주 + AI 가이드'로).\n" +
"  · ⚡ 한 번 누르기: 음정 살짝/딱, 박자, 밝게, 따뜻하게, 노래방 울림, 잡음, 크기, 숨소리, 앞뒤 자르기, 한 키 올리기/내리기.\n" +
"  · 🎨 느낌별 음색 8개: 통기타 포크·맑은 발라드·트로트·R&B·락·라디오·속삭임·몽환. 특정 가수 흉내가 아니라 분위기 묶음이에요.\n" +
"  · ⚠ 이미 녹음된 노래 파일을 열어 바꿀 수 있어요. 남이 부른 곡이라면 개인 연습용으로만 쓰고 바꾼 결과는 공개하지 마세요.\n\n" +
"■ 알아 두기\n  · 이 프로그램은 PC 안에서만 소리를 처리합니다. 녹음이 인터넷으로 나가지 않아요.\n" +
"  · 클로드 버튼은 이 PC에 로그인된 Claude Code를 씁니다(사장님 구독, 따로 돈·키 없음). 가사·아이디어 글만 보냅니다.\n" +
"  · mp3·m4a·wav·aac·wma·flac을 열 수 있어요(윈도우 기본 기능). ogg·opus는 ffmpeg가 깔린 PC에서만.";
            pg.Controls.Add(rt); return pg;
        }

        // ───────────────────────── 녹음·재생 ─────────────────────────
        float[] SelectedBacking()
        {
            switch (cboBacking.SelectedIndex)
            {
                case 1: return MixParts();
                case 2: return songBack;
                case 3: return Composer.Metronome((int)numBpm.Value, 200);
                case 4: return fileBacking;
                default: return null;
            }
        }

        async void StartRec()
        {
            if (busy || rec != null) return;
            StopPlay();
            if (cboBacking.SelectedIndex is 1 or 2 && song == null) { Msg("작곡 탭에서 반주를 먼저 만들거나, '반주 없이'를 고르세요."); return; }
            if (cboBacking.SelectedIndex == 1 && chkPGuide.Checked && !await EnsureSing()) return;
            var bk = SelectedBacking();
            rec = new Recorder();
            if (!rec.Start(cboMic.SelectedIndex, out string err)) { rec = null; Msg(err); return; }
            if (bk != null && !player.Play(bk, 0, out string perr)) SetStatus("반주를 틀 수 없어요: " + perr);
            playBase = bk != null ? 0 : -1; kBase = bk != null && song != null && (cboBacking.SelectedIndex == 2 || (cboBacking.SelectedIndex == 1 && !(AceGuide && chkPGuide.Checked))) ? 0 : -1;
            btnRec.Enabled = false; btnStopRec.Enabled = true; btnPlay.Enabled = false;
            SetStatus("● 녹음 중… 노래를 부르세요. 다 부르면 [■ 녹음 멈춤]" + (bk != null ? "  (반주 나오는 중 — 이어폰 추천)" : ""));
        }

        void StopRec()
        {
            if (rec == null) return;
            var x = rec.Stop(); rec = null; player.Stop(); playBase = -1; kBase = -1;
            btnRec.Enabled = true; btnStopRec.Enabled = false; btnPlay.Enabled = true; level.Value = 0;
            if (x.Length < SR / 2) { Msg("녹음이 너무 짧아요. 다시 해 주세요."); return; }
            PushUndo(); vocal = x; wave.ClearSel(); wave.ZoomAll(); wave.Cursor0 = 0;
            string saved = "";
            try { Directory.CreateDirectory(outDir); var p = Path.Combine(outDir, "녹음_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".wav"); Wav.Write(p, x); saved = "  원본 저장: " + Path.GetFileName(p); } catch { }
            RefreshWave(true);
            SetStatus($"녹음 끝: {x.Length / (double)SR:0.0}초.{saved}  → [▶ 듣기] 또는 [내 녹음 분석 · 추천]");
        }

        void Play()
        {
            if (rec != null || vocal.Length == 0) { if (vocal.Length == 0) SetStatus("들을 녹음이 없습니다."); return; }
            StopPlay();
            int s = wave.HasSel ? wave.SelStart : Math.Min(wave.Cursor0, vocal.Length - 1), e = wave.HasSel ? wave.SelEnd : vocal.Length;
            var bk = chkWithBacking.Checked ? SelectedBacking() : null;
            if (cboBacking.SelectedIndex == 3) bk = null; // 메트로놈은 녹음 때만
            float[] mix = bk == null ? vocal : Dsp.Mix(vocal, 1.0, bk, 0.55);
            float pk = Dsp.Peak(mix); if (pk > 0.99f) mix = Dsp.Normalize(mix, -1);
            var seg = new float[Math.Max(1, e - s)]; Array.Copy(mix, s, seg, 0, Math.Min(seg.Length, mix.Length - s));
            if (!player.Play(seg, 0, out string err)) { Msg(err); return; }
            playBase = s; playEnd = e; kBase = bk != null && song != null && (cboBacking.SelectedIndex == 2 || (cboBacking.SelectedIndex == 1 && !(AceGuide && chkPGuide.Checked))) ? s : -1;
        }
        void StopPlay() { player.Stop(); playBase = -1; aiPlaying = false; if (rec == null) kBase = -1; wave.Playhead = -1; wave.Invalidate(); KaraokeTick(); }

        void PlaySong(bool withMelody)
        {
            if (song == null) { Msg("먼저 [작곡하기]를 누르세요."); return; }
            StopPlay(); if (!player.Play(withMelody ? songFull : songBack, 0, out string err)) Msg(err);
            SetStatus("▶ " + (withMelody ? "반주+가이드 멜로디" : "반주만") + " 재생 중 — " + song.Summary);
        }

        void OnTick()
        {
            KaraokeTick();
            if (aiPlaying && !player.Playing) StopPlay();
            if (rec != null) { level.Value = (int)Math.Min(100, rec.Level * 100); lblTime.Text = WaveView.FormatTime(rec.Seconds); lblTime.ForeColor = rec.Level > 0.97 ? Red : Navy; return; }
            if (playBase >= 0 && tabs.SelectedIndex == 0)
            {
                if (player.Playing) { wave.Playhead = playBase + player.Position; lblTime.Text = WaveView.FormatTime(wave.Playhead / (double)SR); wave.Invalidate(); }
                else { StopPlay(); }
            }
        }

        // ───────────────────────── 편집 공통 ─────────────────────────
        void PushUndo()
        {
            if (vocal.Length == 0) return; undo.Add(vocal); redo.Clear();
            // 긴 노래(3~5분)는 되돌리기를 메모리 약 600MB 안에서만 남김
            while (undo.Count > 20 || (undo.Count > 3 && undo.Sum(u => (long)u.Length) > 150_000_000L)) undo.RemoveAt(0);
        }
        void Undo() { if (busy || undo.Count == 0) return; redo.Add(vocal); vocal = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); RefreshWave(false); SetStatus("되돌렸습니다. (남은 되돌리기 " + undo.Count + "번)"); }
        void Redo() { if (busy || redo.Count == 0) return; undo.Add(vocal); vocal = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); RefreshWave(false); SetStatus("다시 했습니다."); }

        void RefreshWave(bool analyze)
        {
            wave.Data = vocal; wave.Track = null; UpdateSel();
            int ver = ++analyzeVer; var x = vocal;
            if (x.Length == 0) return;
            Task.Run(() => { var pt = Dsp.Yin(x); var a = analyze ? Dsp.Analyze(x, pt) : null; return (pt, a); }).ContinueWith(tk =>
            {
                if (tk.IsFaulted || ver != analyzeVer || IsDisposed) return;
                BeginInvoke(new Action(() => { track = tk.Result.pt; wave.Track = track; wave.Invalidate(); if (tk.Result.a != null) { ana = tk.Result.a; ShowAdvice(false); } }));
            });
        }

        void UpdateSel()
        {
            if (vocal.Length == 0) { lblSel.Text = "편집 범위: (녹음 없음)"; return; }
            lblSel.Text = wave.HasSel ? $"편집 범위: 고른 구간 {WaveView.FormatTime(wave.SelStart / (double)SR)} ~ {WaveView.FormatTime(wave.SelEnd / (double)SR)} ({(wave.SelEnd - wave.SelStart) / (double)SR:0.0}초)" : $"편집 범위: 전체 ({vocal.Length / (double)SR:0.0}초)";
        }

        void UpdateGrid()
        {
            bool songMode = cboBacking.SelectedIndex is 1 or 2 or 3;
            wave.GridBpm = songMode || ana != null ? (double)numBpm.Value : 0; wave.GridStartSec = 0; wave.Invalidate();
        }

        (int s, int e) Range() => wave.HasSel ? (wave.SelStart, wave.SelEnd) : (0, vocal.Length);

        void Busy(bool on, string msg = null)
        {
            busy = on; UseWaitCursor = on; tabs.Enabled = !on || true;
            foreach (TabPage p in editTabs.TabPages) p.Enabled = !on;
            if (msg != null) SetStatus(msg);
        }

        async Task<bool> DoEdit(string name, Func<float[], float[]> f, bool keepLength, bool whole = false)
        {
            if (busy) return false;
            if (vocal.Length == 0) { Msg("먼저 [● 녹음]을 하거나 [열기]로 WAV 파일을 넣으세요."); return false; }
            StopPlay();
            var (s, e) = whole ? (0, vocal.Length) : Range(); var src = vocal; bool sel = !whole && wave.HasSel;
            Busy(true, "⏳ " + name + " 하는 중…");
            float[] y;
            try { y = await Task.Run(() => ApplyRegion(src, s, e, f, keepLength)); }
            catch (Exception ex) { Busy(false, "⚠ " + name + " 실패: " + ex.Message); return false; }
            PushUndo(); vocal = y;
            if (sel) { if (keepLength) wave.SetSel(s, e); else wave.SetSel(s, Math.Min(y.Length, s + (y.Length - (src.Length - (e - s))))); }
            RefreshWave(false);
            Busy(false, "✔ " + name + " 적용 (" + (sel ? "고른 구간" : "전체") + ").  마음에 안 들면 [↶ 되돌리기]");
            return true;
        }

        public static float[] ApplyRegion(float[] x, int s, int e, Func<float[], float[]> f, bool keep)
        {
            if (s <= 0 && e >= x.Length) return f(x);
            int m = keep ? SR / 5 : 0, a = Math.Max(0, s - m), b = Math.Min(x.Length, e + m);
            var seg = new float[b - a]; Array.Copy(x, a, seg, 0, seg.Length);
            var p = f(seg);
            if (keep)
            {
                var y = (float[])x.Clone(); int fade = SR / 50;
                for (int i = s; i < e; i++)
                {
                    float v = i - a < p.Length ? p[i - a] : 0;
                    float w = 1;
                    if (s > 0) w = Math.Min(w, (i - s) / (float)fade);
                    if (e < x.Length) w = Math.Min(w, (e - 1 - i) / (float)fade);
                    w = Math.Max(0, Math.Min(1, w));
                    y[i] = x[i] * (1 - w) + v * w;
                }
                return y;
            }
            var r = new float[x.Length - (e - s) + p.Length];
            Array.Copy(x, 0, r, 0, s); Array.Copy(p, 0, r, s, p.Length); Array.Copy(x, e, r, s + p.Length, x.Length - e);
            int fd = Math.Min(SR / 200, p.Length / 2);
            for (int i = 0; i < fd; i++) { float w = i / (float)fd; if (s > 0) r[s + i] *= w; if (e < x.Length) r[s + p.Length - 1 - i] *= w; }
            return r;
        }

        // ───── 음정 ─────
        Dsp.TuneOptions TuneOpts()
        {
            var o = new Dsp.TuneOptions { Strength = tbStrength.Value / 100.0, RetuneMs = tbSpeed.Value, KeepVibrato = chkVib.Checked };
            int key = cboKey.SelectedIndex - 1; bool? minor = cboScale.SelectedIndex == 1 ? false : cboScale.SelectedIndex == 2 ? true : (bool?)null;
            if (key < 0 && song != null && cboBacking.SelectedIndex is 1 or 2) { key = song.Key; minor ??= song.Minor; }
            if (key < 0 && ana != null) { key = ana.Key; minor ??= ana.IsMinor; }
            o.Key = Math.Max(0, key);
            o.Scale = cboScale.SelectedIndex == 3 || key < 0 ? Dsp.Chromatic : (minor == true ? Dsp.Minor : Dsp.Major);
            return o;
        }

        async Task DoTune()
        {
            if (vocal.Length > 0 && ana == null && cboKey.SelectedIndex == 0) await AnalyzeNow(false);
            var o = TuneOpts(); double b = 0, a = 0;
            if (await DoEdit("음정 보정", x => Dsp.PitchCorrect(x, o, out b, out a), true))
            {
                string keyText = o.Scale == Dsp.Chromatic ? "모든 반음" : Dsp.NoteNames[o.Key] + (o.Scale == Dsp.Minor ? " 단조" : " 장조");
                lblTuneResult.Text = $"평균 어긋남 {b:0}센트 → {a:0}센트  ({keyText})";
                SetStatus($"✔ 음정 보정: 평균 {b:0}센트 어긋남 → {a:0}센트 (반음 = 100센트, 20 이하면 잘 맞는 편). 마음에 안 들면 [↶ 되돌리기]");
            }
        }

        async Task DoTranspose()
        {
            double semi = (double)numSemi.Value, fm = (double)numFormant.Value;
            if (semi == 0 && fm == 0) { Msg("반음이나 목소리 톤 숫자를 먼저 바꾸세요."); return; }
            await DoEdit($"음 높이 {semi:+0.#;-0.#;0}반음 · 톤 {fm:+0.#;-0.#;0}", x => Dsp.Transpose(x, semi, fm), true);
        }

        // ───── 박자 ─────
        double GridBeats() => cboGrid.SelectedIndex == 1 ? 1 : cboGrid.SelectedIndex == 2 ? 0.25 : 0.5;

        async Task DoQuantize()
        {
            double bpm = (double)numBpm.Value, gb = GridBeats(), st = tbQ.Value / 100.0;
            bool songMode = cboBacking.SelectedIndex is 1 or 2 or 3;
            int s = Range().s;
            double g0 = songMode ? -s / (double)SR : -1;
            Dsp.QuantizeResult res = null;
            if (await DoEdit("박자 맞추기", x => Dsp.Quantize(x, bpm, gb, st, g0, out res), false))
            {
                lblTimeResult.Text = res == null ? "" : $"음 {res.Moved}개 옮김 · 평균 어긋남 {res.AvgBeforeMs:0}ms → {res.AvgAfterMs:0}ms";
                if (!songMode) SetStatus("✔ 박자 맞추기: 첫 음을 기준으로 박자 칸을 정했어요. 반주에 맞추려면 '녹음 때 반주'에서 반주를 고른 뒤 하세요.");
            }
        }

        async Task DoSpeed()
        {
            double sp = (double)numSpeed.Value / 100; if (Math.Abs(sp - 1) < 0.001) { Msg("속도 숫자를 100이 아닌 값으로 바꾸세요."); return; }
            await DoEdit($"속도 {numSpeed.Value}%", x => Dsp.TimeStretch(x, sp), false);
        }

        async Task DoNudge()
        {
            double ms = (double)numNudge.Value; if (ms == 0) { Msg("ms 숫자를 넣으세요. 목소리가 늦으면 −80처럼."); return; }
            await DoEdit($"{ms:+0;-0}ms 밀기", x => Dsp.Nudge(x, ms), true, true);
        }

        // ───── 음색 ─────
        void SetTonePreset(int i)
        {
            if (i <= 0) return;
            void S(bool eq, int lc, double lo, double mi, double hi, double air, bool comp, int cp, bool de, int ds, bool dbl, int db, bool dl, int dms, int dfb, int dmx, bool rv, int room, int rmix)
            {
                chkEq.Checked = eq; cboLowCut.SelectedIndex = lc; numLow.Value = (decimal)lo; numMid.Value = (decimal)mi; numHigh.Value = (decimal)hi; numAir.Value = (decimal)air;
                chkComp.Checked = comp; numComp.Value = cp; chkDeess.Checked = de; numDeess.Value = ds; chkDouble.Checked = dbl; numDouble.Value = db;
                chkDelay.Checked = dl; numDelayMs.Value = dms; numDelayFb.Value = dfb; numDelayMix.Value = dmx; chkRev.Checked = rv; numRoom.Value = room; numRevMix.Value = rmix;
            }
            switch (i)
            {
                case 1: S(true, 1, 0, -1, 2, 1.5, true, 45, true, 5, false, 30, false, 330, 30, 25, true, 45, 18); break;
                case 2: S(true, 1, 2, -1.5, 1.5, 2, true, 40, true, 5, false, 30, true, 420, 25, 12, true, 70, 28); break;
                case 3: S(true, 1, -1, 0, 3.5, 3, true, 55, true, 6, true, 25, false, 330, 30, 25, true, 40, 16); break;
                case 4: S(true, 1, 0, 2.5, 2, 1, true, 50, true, 4, false, 30, true, 300, 30, 18, true, 55, 22); break;
                case 5: S(true, 2, -1, 1, 4, 2, true, 70, true, 6, false, 30, false, 330, 30, 25, true, 25, 8); break;
                case 6: S(true, 2, -6, 5, -6, -12, true, 60, false, 5, false, 30, false, 330, 30, 25, true, 20, 8); break;
                case 7: S(true, 1, 1, 0, 2, 1.5, true, 40, true, 5, true, 30, true, 380, 35, 15, true, 90, 35); break;
            }
        }

        Func<float[], float[]> ToneChain()
        {
            bool eq = chkEq.Checked, comp = chkComp.Checked, de = chkDeess.Checked, dbl = chkDouble.Checked, dl = chkDelay.Checked, rv = chkRev.Checked;
            double lc = cboLowCut.SelectedIndex == 1 ? 80 : cboLowCut.SelectedIndex == 2 ? 120 : 0, lo = (double)numLow.Value, mi = (double)numMid.Value, hi = (double)numHigh.Value, air = (double)numAir.Value;
            double cp = (double)numComp.Value / 100, ds = (double)numDeess.Value, db = (double)numDouble.Value / 100;
            double dms = (double)numDelayMs.Value, dfb = (double)numDelayFb.Value / 100, dmx = (double)numDelayMix.Value / 100, room = (double)numRoom.Value / 100, rmix = (double)numRevMix.Value / 100;
            return x =>
            {
                double pk = Dsp.Db(Dsp.Peak(x));
                if (eq) x = Dsp.Eq(x, lc, lo, mi, hi, air);
                if (de && ds > 0) x = Dsp.DeEss(x, ds);
                if (comp && cp > 0) x = Dsp.Compress(x, -12 - 18 * cp, 1.5 + 4.5 * cp);
                if (dbl && db > 0) x = Dsp.Doubler(x, db);
                if (dl && dmx > 0) x = Dsp.Delay(x, dms, dfb, dmx);
                if (rv && rmix > 0) x = Dsp.Reverb(x, room, 0.5, rmix);
                float p2 = Dsp.Peak(x); if (p2 > 0.98f) x = Dsp.Normalize(x, Math.Min(-1, pk));
                return x;
            };
        }

        async Task DoTone() { var f = ToneChain(); await DoEdit("음색", f, true); }

        async Task CutSel(bool keepOnly)
        {
            if (!wave.HasSel) { Msg("파형에서 마우스로 끌어 구간을 먼저 고르세요."); return; }
            int s = wave.SelStart, e = wave.SelEnd; var src = vocal;
            PushUndo();
            if (keepOnly) { var y = new float[e - s]; Array.Copy(src, s, y, 0, y.Length); vocal = Dsp.Fade(y, 0.01, 0.01); }
            else vocal = ApplyRegion(src, s, e, x => new float[0], false);
            wave.ClearSel(); RefreshWave(false); SetStatus(keepOnly ? "✔ 고른 구간만 남겼습니다." : "✔ 고른 구간을 잘라냈습니다.");
            await Task.CompletedTask;
        }

        async Task DoPack(int i)
        {
            if (vocal.Length == 0) { Msg("먼저 녹음하거나 WAV를 여세요."); return; }
            if (ana == null) await AnalyzeNow(false);
            var a = ana; var o = TuneOpts();
            double gate = a != null ? Math.Min(-40, Math.Max(-70, a.NoiseDb + 8)) : -55;
            var steps = new List<(string, Func<float[], float[]>)>();
            Func<float[], float[]> tone(int preset) { SetTonePreset(preset); cboTone.SelectedIndex = preset; return ToneChain(); }
            switch (i)
            {
                case 0: o.Strength = 0.7; o.RetuneMs = 40; o.KeepVibrato = true; steps.Add(("잡음", x => Dsp.Gate(x, gate))); steps.Add(("음정", x => Dsp.PitchCorrect(x, o, out _, out _))); steps.Add(("음색", tone(1))); steps.Add(("크기", x => Dsp.Normalize(x, -1))); break;
                case 1: o.Strength = 0.65; o.RetuneMs = 70; o.KeepVibrato = true; steps.Add(("잡음", x => Dsp.Gate(x, gate))); steps.Add(("음정", x => Dsp.PitchCorrect(x, o, out _, out _))); steps.Add(("음색", tone(2))); steps.Add(("크기", x => Dsp.Normalize(x, -1))); break;
                case 2: o.Strength = 1; o.RetuneMs = 0; o.KeepVibrato = false; steps.Add(("음정", x => Dsp.PitchCorrect(x, o, out _, out _))); steps.Add(("음색", tone(3))); steps.Add(("크기", x => Dsp.Normalize(x, -1))); break;
                case 3: o.Strength = 0.45; o.RetuneMs = 90; o.KeepVibrato = true; steps.Add(("잡음", x => Dsp.Gate(x, gate))); steps.Add(("음정", x => Dsp.PitchCorrect(x, o, out _, out _))); steps.Add(("음색", tone(4))); steps.Add(("크기", x => Dsp.Normalize(x, -1))); break;
                case 4:
                    { double bpm = (double)numBpm.Value; bool songMode = cboBacking.SelectedIndex is 1 or 2 or 3; double g0 = songMode ? -Range().s / (double)SR : -1;
                      steps.Add(("잡음", x => Dsp.Gate(x, gate))); steps.Add(("박자", x => Dsp.Quantize(x, bpm, 0.25, 0.55, g0, out _))); steps.Add(("음색", tone(5))); steps.Add(("크기", x => Dsp.Normalize(x, -1))); }
                    break;
                default: o.Strength = 0.75; o.RetuneMs = 35; steps.Add(("음정", x => Dsp.PitchCorrect(x, o, out _, out _))); steps.Add(("음색", tone(7))); steps.Add(("크기", x => Dsp.Normalize(x, -1))); break;
            }
            bool timeChange = i == 4;
            await DoEdit(Packs[i].name, x => { foreach (var st in steps) x = st.Item2(x); return x; }, !timeChange);
        }

        // ───── 분석·추천 ─────
        async Task AnalyzeNow(bool show)
        {
            if (vocal.Length == 0) { if (show) Msg("먼저 녹음하거나 WAV를 여세요."); return; }
            var x = vocal; Busy(true, "⏳ 녹음 살펴보는 중…");
            try { var r = await Task.Run(() => { var pt = Dsp.Yin(x); return (pt, Dsp.Analyze(x, pt)); }); track = r.pt; ana = r.Item2; wave.Track = track; wave.Invalidate(); }
            finally { Busy(false); }
            ShowAdvice(true);
        }

        void ShowAdvice(bool fillControls)
        {
            if (ana == null) return; var a = ana; var sb = new StringBuilder();
            sb.AppendLine($"■ 내 녹음 살펴보기 ({a.Seconds:0.0}초)\n");
            if (a.VoicedRatio < 0.05) { sb.AppendLine("노래 소리를 거의 못 찾았어요. 마이크가 맞는지, 소리가 너무 작지 않은지 확인하세요."); advice.Text = sb.ToString(); return; }
            sb.AppendLine($"🎵 키: {a.KeyText}  (확실도 {Math.Max(0, a.KeyConf) * 100:0}%)");
            sb.AppendLine($"🎤 음역: {Dsp.NoteName(a.LowMidi)} ~ {Dsp.NoteName(a.HighMidi)}");
            string acc = a.CentsOff < 12 ? "아주 정확해요 👍" : a.CentsOff < 22 ? "조금 흔들려요" : a.CentsOff < 35 ? "꽤 흔들려요" : "많이 흔들려요";
            sb.AppendLine($"🎯 음정: 평균 {a.CentsOff:0}센트 어긋남 → {acc}");
            if (a.Bpm > 0) sb.AppendLine($"🥁 빠르기 짐작: 약 {a.Bpm:0} BPM, 박자 어긋남 평균 {a.TimingMs:0}ms");
            sb.AppendLine($"🔊 크기: 가장 큰 소리 {a.PeakDb:0.0}dB, 노래 평균 {a.VoiceDb:0}dB, 잡음 {a.NoiseDb:0}dB");
            if (a.Clips > 20) sb.AppendLine($"⚠ 소리가 찢어진 곳이 {a.Clips}군데 있어요. 마이크에서 조금 떨어져 다시 녹음하는 게 가장 좋아요.");
            sb.AppendLine("\n■ 추천 (칸에 미리 넣어 두었어요)");
            int strength = a.CentsOff < 12 ? 40 : a.CentsOff < 22 ? 60 : a.CentsOff < 35 ? 75 : 85; int speed = a.CentsOff < 22 ? 60 : 40;
            sb.AppendLine($"① 음정 보정: 세기 {strength}%, 바뀌는 빠르기 {speed}ms, 떨림 살리기 켬");
            bool songMode = cboBacking.SelectedIndex is 1 or 2 or 3;
            double bpm = songMode && song != null ? song.Bpm : a.Bpm;
            if (bpm > 0)
            {
                sb.AppendLine(songMode ? $"② 박자: 반주 빠르기 {bpm:0} BPM에 맞추기, 세기 60%" : $"② 박자: {bpm:0} BPM으로 짐작돼요. 반주 없이 불렀다면 박자 맞추기는 꼭 안 해도 돼요." + (a.TimingMs > 45 ? " (박자가 조금 흔들림 → 세기 50% 추천)" : ""));
            }
            double gate = Math.Min(-40, Math.Max(-70, a.NoiseDb + 8));
            if (a.NoiseDb > -55) sb.AppendLine($"④ 잡음 줄이기: {gate:0}dB (배경 잡음이 조금 있어요)");
            if (a.PeakDb < -10) sb.AppendLine("④ 소리가 작아요 → 크기 맞추기 −1dB");
            string g = song?.Genre ?? "";
            int preset = g == "발라드" ? 2 : g == "댄스팝" ? 3 : g == "트로트" ? 4 : g == "힙합" ? 5 : 1;
            sb.AppendLine($"③ 음색: '{TonePresets[preset]}'");
            sb.AppendLine("\n→ [추천대로 한 번에 다듬기]를 누르면 위 순서대로 합니다.\n→ 녹음 다시 하는 게 나은 경우: 찢어진 소리, 너무 작은 소리, 큰 잡음.");
            advice.Text = sb.ToString();
            if (fillControls)
            {
                tbStrength.Value = strength; tbSpeed.Value = speed; chkVib.Checked = true;
                if (bpm >= 40) numBpm.Value = (decimal)Math.Min(220, bpm);
                numGate.Value = (decimal)Math.Round(gate); cboTone.SelectedIndex = preset;
                if (a.TimingMs > 45) tbQ.Value = 50;
                UpdateGrid();
                SetStatus("✔ 분석 끝. 오른쪽 추천을 읽고, 칸에 넣은 값으로 적용해 보세요.");
            }
        }

        async Task AutoFix()
        {
            if (vocal.Length == 0) { Msg("먼저 녹음하거나 WAV를 여세요."); return; }
            await AnalyzeNow(true);
            var a = ana; if (a == null || a.VoicedRatio < 0.05) return;
            var o = TuneOpts(); double gate = (double)numGate.Value; var tone = ToneChain(); bool doGate = a.NoiseDb > -55;
            await DoEdit("추천대로 다듬기", x =>
            {
                if (doGate) x = Dsp.Gate(x, gate);
                x = Dsp.PitchCorrect(x, o, out _, out _);
                x = tone(x);
                return Dsp.Normalize(x, -1);
            }, true);
        }

        // ───────────────────────── 파일 ─────────────────────────
        async Task OpenSong(string path = null)
        {
            if (busy || rec != null) return;
            if (path == null)
                using (var d = new OpenFileDialog { Filter = MediaFile.Filter, Title = "내 노래 파일 올리기 (mp3·m4a·wav 등)" })
                { if (d.ShowDialog(this) != DialogResult.OK) return; path = d.FileName; }
            StopPlay(); Busy(true, "⏳ 노래 파일 여는 중… " + Path.GetFileName(path));
            try
            {
                var x = await Task.Run(() => MediaFile.Read(path));
                if (x.Length < SR / 4) throw new Exception("소리가 너무 짧거나 비어 있어요.");
                PushUndo(); vocal = x; wave.ClearSel(); wave.ZoomAll(); wave.Cursor0 = 0; RefreshWave(true);
                Busy(false, $"✔ 올렸어요: {Path.GetFileName(path)} ({WaveView.FormatTime(x.Length / (double)SR)})  → 한 번 누르기·느낌별 음색·①~⑤로 다듬고 [저장]. 반주 없이 목소리만 녹음된 파일이 가장 잘 돼요. (남의 곡이면 개인 연습용으로만)");
            }
            catch (Exception ex) { Busy(false, "⚠ 열기 실패"); Msg(ex.Message); }
        }

        void PickBackingFile()
        {
            using (var d = new OpenFileDialog { Filter = "WAV 소리 파일|*.wav", Title = "반주 WAV 파일 열기" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) { cboBacking.SelectedIndex = 0; return; }
                try { fileBacking = Wav.Read(d.FileName); fileBackingName = Path.GetFileName(d.FileName); SetStatus("반주: " + fileBackingName); }
                catch (Exception ex) { Msg(ex.Message); cboBacking.SelectedIndex = 0; }
            }
        }

        string AskSave(string name, string ext, string filter)
        {
            Directory.CreateDirectory(outDir);
            using (var d = new SaveFileDialog { Filter = filter, InitialDirectory = outDir, FileName = name + "_" + DateTime.Now.ToString("MMdd_HHmm") + "." + ext })
                return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
        }

        void SaveVocal(bool mix)
        {
            if (vocal.Length == 0) { Msg("저장할 녹음이 없습니다."); return; }
            float[] x = vocal;
            if (mix)
            {
                var bk = cboBacking.SelectedIndex == 3 ? null : SelectedBacking();
                if (bk == null) { Msg("합칠 반주가 없습니다. '녹음 때 반주'에서 작곡 반주나 반주 파일을 고르세요."); return; }
                if (cboBacking.SelectedIndex == 1 && songBack != null) bk = songBack; // 완성곡에는 가이드 멜로디 빼기
                x = Dsp.Normalize(Dsp.Mix(vocal, 1.0, bk, 0.6), -1);
            }
            var p = AskSave(mix ? "완성곡" : "목소리", "wav", "WAV 소리 파일|*.wav"); if (p == null) return;
            Wav.Write(p, x); SetStatus("✔ 저장: " + p);
        }

        void SaveText(string text, string name, string ext)
        {
            if (string.IsNullOrWhiteSpace(text)) { Msg("저장할 내용이 없습니다."); return; }
            var p = AskSave(name, ext, "글 파일|*." + ext); if (p == null) return;
            File.WriteAllText(p, text, new UTF8Encoding(true)); SetStatus("✔ 저장: " + p);
        }

        // ───────────────────────── 작사 ─────────────────────────
        Lyricist.Options LyricOpts() => new Lyricist.Options { Keywords = txtKeywords.Text, Mood = (string)cboLMood.SelectedItem, Genre = (string)cboLGenre.SelectedItem, Structure = (string)cboLStruct.SelectedItem, Seed = lyricSeed, Rhyme = chkRhyme.Checked };

        void MakeLyrics(bool another)
        {
            if (string.IsNullOrWhiteSpace(txtKeywords.Text)) { Msg("키워드를 하나 이상 넣으세요. 예: 바다, 첫사랑"); return; }
            if (another) lyricSeed++;
            txtLyrics.Text = Lyricist.Write(LyricOpts()).Replace("\n", "\r\n");
            SetStatus("✔ 가사를 만들었어요. 직접 고쳐도 되고, [다른 버전]으로 다시 뽑을 수 있어요.");
        }

        async Task ClaudeLyrics()
        {
            if (string.IsNullOrWhiteSpace(txtKeywords.Text)) { Msg("키워드를 하나 이상 넣으세요."); return; }
            lblClaudeL.Text = "⏳ 클로드가 가사를 쓰는 중… (30초~2분)"; SetStatus(lblClaudeL.Text);
            try
            {
                var ans = await ClaudeCli.Ask(ClaudeCli.LyricPrompt(LyricOpts(), txtExtra.Text), ClaudeCli.LyricSystem);
                txtLyrics.Text = ans.Replace("\r", "").Replace("\n", "\r\n");
                lblClaudeL.Text = "✔ 클로드가 쓴 가사입니다. 마음대로 고쳐 쓰세요."; SetStatus(lblClaudeL.Text);
            }
            catch (Exception ex) { lblClaudeL.Text = "⚠ " + ex.Message; SetStatus(lblClaudeL.Text); }
        }

        // ───────────────────────── 작곡 ─────────────────────────
        void ReadIdea()
        {
            var idea = IdeaFromUi(); var notes = new List<string>();
            Composer.ReadIdeaText(txtIdea.Text, idea, notes);
            IdeaToUi(idea);
            SetStatus(notes.Count > 0 ? "아이디어에서 찾음: " + string.Join(", ", notes) + "  → [작곡하기]" : "아는 낱말을 못 찾았어요. 장르·분위기를 직접 고르거나 [🤖 클로드에게 묻기]를 써 보세요.");
        }

        async Task ClaudeIdea()
        {
            if (string.IsNullOrWhiteSpace(txtIdea.Text)) { Msg("아이디어를 한 줄 적어 주세요."); return; }
            lblClaudeC.Text = "⏳ 클로드가 생각하는 중… (30초~2분)";
            try
            {
                var ans = await ClaudeCli.Ask(ClaudeCli.IdeaPrompt(txtIdea.Text), ClaudeCli.IdeaSystem);
                var idea = IdeaFromUi(); var notes = ClaudeCli.ApplyIdea(ans, idea); IdeaToUi(idea);
                var why = string.Join(" ", ans.Replace("\r", "").Split('\n').Where(l => !l.Contains("장르=") && l.Trim().Length > 0)).Trim();
                lblClaudeC.Text = notes.Count > 0 ? "✔ 클로드 추천: " + string.Join(", ", notes) : "⚠ 클로드 답을 읽지 못했어요. 다시 눌러 주세요.";
                if (why.Length > 0) lblClaudeC.Text += "\n   " + (why.Length > 160 ? why.Substring(0, 160) + "…" : why);
                SetStatus("클로드 추천을 칸에 넣었습니다 → [작곡하기]");
            }
            catch (Exception ex) { lblClaudeC.Text = "⚠ " + ex.Message; }
        }

        SongIdea IdeaFromUi()
        {
            var i = new SongIdea
            {
                Genre = (string)cboGenre.SelectedItem, Mood = (string)cboMood.SelectedItem, Bpm = (int)numCBpm.Value, Key = cboCKey.SelectedIndex - 1,
                Minor = cboMode.SelectedIndex - 1, Voice = (string)cboVoice.SelectedItem, Length = (string)cboLen.SelectedItem, Seed = songSeed, CustomChords = txtChords.Text,
                Lyrics = chkUseLyrics.Checked ? txtLyrics.Text : "",
            };
            if (chkMyRange.Checked && ana != null && ana.HighMidi > ana.LowMidi + 5) { i.LowMidi = Math.Round(ana.LowMidi); i.HighMidi = Math.Round(ana.HighMidi); }
            return i;
        }
        void IdeaToUi(SongIdea i)
        {
            cboGenre.SelectedItem = i.Genre; cboMood.SelectedItem = i.Mood; numCBpm.Value = Math.Max(0, Math.Min(200, i.Bpm));
            cboCKey.SelectedIndex = i.Key + 1; cboMode.SelectedIndex = i.Minor + 1; cboVoice.SelectedItem = i.Voice; txtChords.Text = i.CustomChords ?? "";
        }

        async Task DoCompose(bool another)
        {
            if (busy) return;
            if (another) songSeed++;
            var idea = IdeaFromUi(); StopPlay();
            Busy(true, "⏳ 작곡하는 중… (반주 소리를 만드는 데 몇 초 걸려요)");
            try
            {
                var r = await Task.Run(() => { var s = Composer.Compose(idea); return (s, Composer.Render(s, true, true), Composer.Render(s, true, false)); });
                song = r.s; songFull = r.Item2; songBack = r.Item3; songSing = null; KaraokeRefresh();
                if (HumanSinger.Available && cboGuideVoice.SelectedIndex < 2) cboGuideVoice.SelectedIndex = song.Idea?.Voice == "여자" ? 0 : 1;
                else if (AceSinger.Available && cboGuideVoice.SelectedIndex >= 3) cboGuideVoice.SelectedIndex = song.Idea?.Voice == "여자" ? 3 : 4;
                numBpm.Value = song.Bpm;
                txtChart.Text = (song.Summary + "\r\n\r\n" + "멜로디 음역: " + (song.Melody.Count > 0 ? Dsp.NoteName(song.Melody.Min(n => n.Midi)) + " ~ " + Dsp.NoteName(song.Melody.Max(n => n.Midi)) : "-") + "\r\n\r\n" + song.Chart).Replace("\r\n", "\n").Replace("\n", "\r\n");
                Busy(false, "✔ 작곡 끝: " + song.Summary + "  → [▶ 반주+멜로디]로 들어 보세요.");
            }
            catch (Exception ex) { Busy(false, "⚠ 작곡 실패: " + ex.Message); }
        }

        void SaveSong()
        {
            if (song == null) { Msg("먼저 [작곡하기]를 누르세요."); return; }
            var p = AskSave("반주_" + song.Genre, "wav", "WAV 소리 파일|*.wav"); if (p == null) return;
            Wav.Write(p, songBack); Wav.Write(Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + "_멜로디포함.wav"), songFull);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + "_코드표.txt"), txtChart.Text, new UTF8Encoding(true));
            SetStatus("✔ 저장: 반주 WAV, 멜로디 포함 WAV, 코드표 txt → " + Path.GetDirectoryName(p));
        }

        void SaveMidi()
        {
            if (song == null) { Msg("먼저 [작곡하기]를 누르세요."); return; }
            var p = AskSave("노래_" + song.Genre, "mid", "MIDI 파일|*.mid"); if (p == null) return;
            Composer.SaveMidi(song, p); SetStatus("✔ MIDI 저장: " + p);
        }

        // ───────────────────────── 마이크·헤드셋 연결 알림 ─────────────────────────
        void InitDevices()
        {
            devTimer = new Timer { Interval = 700 }; devTimer.Tick += (s, e) => { devTimer.Stop(); OnDevicesChanged(); };
            bannerTimer = new Timer { Interval = 12000 }; bannerTimer.Tick += (s, e) => { bannerTimer.Stop(); banner.Visible = false; };
            try
            {
                devWatch = new DeviceWatcher();
                devWatch.Changed += () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(KickDevices)); } catch { } };
                devs = devWatch.Active();
            }
            catch { }
            string extra = devWatch != null && devWatch.Listening ? "" : "   (자동 알림을 못 켰어요: 꽂은 뒤 창을 한 번 눌러 주세요)";
            ShowBanner(DeviceWatcher.Summary(devs) + extra, false);
        }

        void KickDevices() { devTimer.Stop(); devTimer.Start(); } // 꽂을 때 알림이 여러 번 와서 0.7초 모아서 한 번만

        const int WM_DEVICECHANGE = 0x0219;
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_DEVICECHANGE && devTimer != null) KickDevices();
        }

        void OnDevicesChanged()
        {
            if (devWatch == null) { RefreshMicList(null, out _); return; }
            var now = devWatch.Active();
            var msgs = DeviceWatcher.Describe(devs, now);
            var addedMic = now.FirstOrDefault(d => d.Capture && !devs.Any(o => o.Id == d.Id));
            bool lostMic = devs.Any(d => d.Capture && !now.Any(n => n.Id == d.Id));
            devs = now;
            RefreshMicList(addedMic?.Name, out string picked);
            if (picked != null) msgs.Add("→ 녹음 마이크를 '" + picked + "'(으)로 바꿨어요");
            if (lostMic && rec != null) msgs.Add("⚠ 녹음 중에 마이크가 빠졌어요. [■ 녹음 멈춤]을 누르고 다시 꽂아 주세요");
            if (msgs.Count > 0) ShowBanner(string.Join("    ", msgs), msgs.Any(x => x.Contains("빠짐")) && addedMic == null);
        }

        /// <summary>마이크 목록 다시 읽기. 새로 꽂은 마이크가 있으면(녹음 중 아닐 때) 그걸 고름</summary>
        void RefreshMicList(string newMic, out string picked)
        {
            picked = null;
            List<string> names; try { names = WinMM.InputDevices(); } catch { names = new List<string>(); }
            string cur = cboMic.SelectedItem as string;
            cboMic.BeginUpdate(); cboMic.Items.Clear();
            foreach (var n in names) cboMic.Items.Add(n);
            if (names.Count == 0) cboMic.Items.Add("(마이크 없음)");
            int idx = names.IndexOf(cur);
            if (rec == null && newMic != null) { int m = DeviceWatcher.MatchIndex(names, newMic); if (m >= 0 && m != idx) { idx = m; picked = names[m]; } }
            cboMic.SelectedIndex = Math.Max(0, Math.Min(cboMic.Items.Count - 1, idx));
            cboMic.EndUpdate();
        }

        void ShowBanner(string text, bool warn)
        {
            banner.Text = text; banner.BackColor = warn ? Color.FromArgb(0xFF, 0xEC, 0xC7) : Color.FromArgb(0xD8, 0xF7, 0xF0);
            banner.Visible = true; bannerTimer.Stop(); bannerTimer.Start();
            SetStatus(text);
        }

        // ───────────────────────── 기타 ─────────────────────────
        void SetStatus(string s) { status.Text = s; }
        void Msg(string s) { if (!ShowInTaskbar) { SetStatus(s); return; } MessageBox.Show(this, s, "단디 노래만들기", MessageBoxButtons.OK, MessageBoxIcon.Information); }

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(settingsFile)) return;
                foreach (var l in File.ReadAllLines(settingsFile))
                {
                    var kv = l.Split(new[] { '=' }, 2); if (kv.Length < 2) continue;
                    if (kv[0] == "mic" && int.TryParse(kv[1], out int m) && m < cboMic.Items.Count) cboMic.SelectedIndex = m;
                    if (kv[0] == "keywords") txtKeywords.Text = kv[1];
                }
            }
            catch { }
        }
        void SaveSettings()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)); File.WriteAllLines(settingsFile, new[] { "mic=" + cboMic.SelectedIndex, "keywords=" + txtKeywords.Text.Replace("\n", " ") }); } catch { }
        }

        /// <summary>화면 점검용: 가짜 노래를 넣고 원하는 탭을 띄움</summary>
        public async Task Demo(string what)
        {
            vocal = SelfTest.FakeVoice(out _, 8); RefreshWave(false);
            var r = await Task.Run(() => { var pt = Dsp.Yin(vocal); return (pt, Dsp.Analyze(vocal, pt)); }); track = r.pt; ana = r.Item2; wave.Track = track;
            switch (what)
            {
                case "edit": ShowAdvice(true); wave.SetSel(SR * 2, SR * 5); break;
                case "tone": ShowAdvice(true); editTabs.SelectedIndex = 4; break;
                case "time": ShowAdvice(true); editTabs.SelectedIndex = 3; break;
                case "pack": ShowAdvice(true); editTabs.SelectedIndex = 6; break;
                case "vibe": ShowAdvice(true); editTabs.SelectedIndex = 1; break;
                case "quick": ShowAdvice(true); editTabs.SelectedIndex = 0; break;
                case "karaoke":
                    tabs.SelectedIndex = 1; MakeLyrics(false); chkUseLyrics.Checked = true; await DoCompose(false); tabs.SelectedIndex = 0; cboBacking.SelectedIndex = 1;
                    { var ls = Singer.LyricLines(song); if (ls.Count > 0) { var l0 = ls[0]; kv.Hold = true; kv.SetTime(l0.Notes[Math.Min(l0.Notes.Count - 1, 5)] + 0.05); } }
                    break;
                case "lyrics": tabs.SelectedIndex = 1; MakeLyrics(false); break;
                case "compose": tabs.SelectedIndex = 1; MakeLyrics(false); tabs.SelectedIndex = 2; await DoCompose(false); break;
                case "guide": tabs.SelectedIndex = 4; break;
                case "review":
                    tabs.SelectedIndex = 1; MakeLyrics(false); chkUseLyrics.Checked = true; await DoCompose(false); tabs.SelectedIndex = 3;
                    lastFacts = ReviewFacts(); lastReview = SongReview.Parse(SelfTest.SampleReview);
                    rtRv.Text = SongReview.Pretty(lastReview) + "\n\n— 클로드에게 보낸 숫자 —\n" + lastFacts; ShowScores(lastReview);
                    foreach (var it in lastReview.Top) lstRv.Items.Add(new SongReview.Item { Text = "★ " + it.Text, Go = it.Go });
                    foreach (var p in lastReview.Parts) foreach (var it in p.Items.Where(i => i.Go != null)) lstRv.Items.Add(it);
                    break;
                case "devsim": // 마이크를 방금 꽂은 것처럼: 기억해 둔 목록에서 마이크를 빼고 다시 비교
                    devs = devs.Where(d => !d.Capture).ToList(); OnDevicesChanged(); break;
            }
            wave.Invalidate();
        }
    }
}
