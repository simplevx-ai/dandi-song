using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Dandi
{
    // v0.3.0: 🔎 클로드 점검 — 내 가사·작곡·녹음을 현업 눈으로 점검
    partial class MainForm
    {
        CheckBox chkRvLyr, chkRvSong, chkRvVoc, chkRvWeb;
        TextBox txtRvAsk; RichTextBox rtRv; ListBox lstRv; Label lblRv; FlowLayoutPanel scoreBar;
        SongReview.Result lastReview; string lastFacts = ""; bool reviewing;

        TabPage ReviewTab()
        {
            var pg = Page("🔎 클로드 점검");
            var t = Grid();
            chkRvLyr = new CheckBox { Text = "가사", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            chkRvSong = new CheckBox { Text = "작곡(코드·멜로디·구성)", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            chkRvVoc = new CheckBox { Text = "내 녹음·편집한 노래", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            Row(t, "점검할 것", Flow(chkRvLyr, chkRvSong, chkRvVoc), "있는 것만 점검해요. 클로드는 소리를 못 들어서, 프로그램이 녹음을 숫자(키·음정·박자·크기·잡음)로 바꿔 함께 보냅니다.",
                "가사는 [작사] 탭, 작곡은 [작곡] 탭, 녹음은 [녹음·편집] 탭(올린 노래 파일 포함)에 있는 것을 씁니다.");
            chkRvWeb = new CheckBox { Text = "2026년 요즘 흐름을 웹 검색으로 확인 (1~3분 더 걸림)", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            Row(t, "요즘 흐름", chkRvWeb, null, "켜면 클로드가 최근 음원 차트·숏폼 흐름을 직접 찾아보고 비교합니다. 끄면 클로드가 아는 흐름으로 빨리 답해요.");
            txtRvAsk = new TextBox { Width = 560, Margin = new Padding(3, 5, 3, 3) };
            Row(t, "더 묻고 싶은 것", txtRvAsk, "(선택) 예: 후렴이 약한지, 트로트로 바꾸면 어떨지", "특히 궁금한 것을 한 줄로 쓰면 그 부분도 답해 줍니다.");
            var bGo = Btn("🔎 클로드 점검 시작", async (s, e) => await DoReview(), Navy, 190);
            var bCopy = Btn("📋 점검 요청 복사", (s, e) => CopyReviewRequest());
            var bSave = Btn("결과 저장(txt)", (s, e) => SaveText(rtRv.Text, "클로드점검", "txt"));
            lblRv = L("", false, Gray);
            Tip(bGo, "집 PC의 클로드(내 계정)가 현업 작사가·작곡가·믹싱 엔지니어 눈으로 점검해요. 돈 드는 키는 안 씁니다. 1~4분 걸려요.");
            Tip(bCopy, "클로드가 없는 PC에서는 이 단추로 복사해서 클로드 앱·웹(claude.ai)에 붙여 넣으세요. 결과가 같은 양식으로 나와요.");
            Row(t, "", Flow(bGo, bCopy, bSave, lblRv), null);

            scoreBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(8, 4, 8, 0), WrapContents = false };
            ShowScores(null);

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
            rtRv = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Malgun Gothic", 10.5f), DetectUrls = true };
            rtRv.LinkClicked += (s, e) => { try { if (e.LinkText.StartsWith("http")) Process.Start(e.LinkText); } catch { } };
            rtRv.Text = "여기에 점검 결과가 나옵니다.\n\n■ 이렇게 써요\n  1) 가사를 쓰고(작사), 작곡하고, 녹음하거나 내 노래 파일을 올려 다듬어요.\n  2) [🔎 클로드 점검 시작]을 누르면 ① 요즘 흐름 ② 작사가 눈 ③ 작곡가·편곡가 눈 ④ 녹음·믹스 ⑤ 넣으면 좋은 것 ⑥ 점수와 먼저 고칠 3가지가 나와요.\n  3) 오른쪽 '고칠 곳'을 누르면 그 기능(작사 줄·작곡 탭·편집 칸)으로 바로 갑니다.\n\n⚠ 내 곡을 점검하는 기능이에요. 남의 곡을 따라 하라는 조언은 하지 않게 해 두었어요. 점수와 흐름 판단은 참고용입니다.";
            split.Panel1.Controls.Add(rtRv);
            lstRv = new ListBox { Dock = DockStyle.Fill, Font = new Font("Malgun Gothic", 10f), HorizontalScrollbar = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            lstRv.Click += (s, e) => { if (lstRv.SelectedItem is SongReview.Item it && it.Go != null) GoReview(it.Go); };
            Tip(lstRv, "'→' 표시가 있는 줄을 누르면 그 기능으로 바로 갑니다.");
            split.Panel2.Controls.Add(lstRv);
            split.Panel2.Controls.Add(new Label { Dock = DockStyle.Top, Height = 26, Text = "✏ 고칠 곳 (누르면 그 기능으로)", Font = FB, ForeColor = Navy });
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 6) }; body.Controls.Add(split);
            pg.Controls.Add(body); pg.Controls.Add(scoreBar); pg.Controls.Add(t);
            pg.Layout += (s, e) => { try { if (split.Width > 400) split.SplitterDistance = (int)(split.Width * 0.58); } catch { } };
            return pg;
        }

        void ShowScores(SongReview.Result r)
        {
            scoreBar.Controls.Clear();
            var names = new[] { ("요즘흐름", "① 요즘 흐름"), ("가사", "② 가사"), ("작곡편곡", "③ 작곡·편곡"), ("녹음믹스", "④ 녹음·믹스"), ("완성도", "⑥ 완성도") };
            foreach (var (key, label) in names)
            {
                int? v = r?.Scores.Where(x => x.Name.Contains(key.Substring(0, 2))).Select(x => (int?)x.Score).FirstOrDefault();
                var c = v == null ? Gray : v >= 8 ? Color.FromArgb(0x0E, 0x8A, 0x74) : v >= 6 ? Blue : Color.FromArgb(0xD9, 0x48, 0x3B);
                scoreBar.Controls.Add(new Label { AutoSize = true, Margin = new Padding(4, 6, 14, 0), Font = new Font("Malgun Gothic", 12f, FontStyle.Bold), ForeColor = c, Text = label + "  " + (v == null ? "-" : v + "/10") });
            }
        }

        string ReviewFacts()
        {
            var v = vocal != null && vocal.Length > SR ? vocal : null;
            if (v != null && ana == null) { var pt = Dsp.Yin(v); track = pt; ana = Dsp.Analyze(v, pt); }
            return SongReview.Facts(txtLyrics.Text, song, v, ana, chkRvLyr.Checked, chkRvSong.Checked, chkRvVoc.Checked);
        }

        async Task DoReview()
        {
            if (reviewing) return;
            bool hasL = chkRvLyr.Checked && SongReview.LyricLines(txtLyrics.Text).Count > 0, hasS = chkRvSong.Checked && song != null, hasV = chkRvVoc.Checked && vocal != null && vocal.Length > SR;
            if (!hasL && !hasS && !hasV) { Msg("점검할 것이 없어요. [작사]에서 가사를 쓰거나, [작곡]에서 작곡하거나, [녹음·편집]에서 녹음·노래 파일 올리기를 먼저 해 주세요."); return; }
            reviewing = true; var sw = Stopwatch.StartNew();
            var timer = new Timer { Interval = 1000 }; timer.Tick += (s, e) => lblRv.Text = $"⏳ 클로드가 점검 중… {sw.Elapsed.TotalSeconds:0}초";
            try
            {
                lblRv.Text = "⏳ 숫자 뽑는 중…"; SetStatus("⏳ 클로드 점검: 노래를 숫자로 바꾸는 중…");
                lastFacts = await Task.Run(() => ReviewFacts());
                rtRv.Text = "⏳ 클로드가 점검 중이에요 (웹 검색을 켜면 1~4분).\n\n— 클로드에게 보낸 숫자 —\n" + lastFacts;
                lstRv.Items.Clear(); ShowScores(null); timer.Start();
                SetStatus("⏳ 클로드 점검 중… (집 PC 클로드 계정 사용)");
                var ans = await SongReview.Ask(lastFacts, chkRvWeb.Checked, txtRvAsk.Text);
                timer.Stop(); sw.Stop();
                lastReview = SongReview.Parse(ans);
                rtRv.Text = SongReview.Pretty(lastReview) + "\n\n— 클로드에게 보낸 숫자(프로그램이 잰 값) —\n" + lastFacts;
                ShowScores(lastReview);
                lstRv.Items.Clear();
                foreach (var it in lastReview.Top) lstRv.Items.Add(new SongReview.Item { Text = "★ " + it.Text, Go = it.Go });
                foreach (var p in lastReview.Parts) foreach (var it in p.Items.Where(i => i.Go != null)) lstRv.Items.Add(it);
                lblRv.Text = $"✔ {sw.Elapsed.TotalSeconds:0}초 걸림"; SetStatus($"✔ 클로드 점검 끝 ({sw.Elapsed.TotalSeconds:0}초). 오른쪽 '고칠 곳'을 누르면 그 기능으로 갑니다.");
            }
            catch (Exception ex) { timer.Stop(); lblRv.Text = ""; rtRv.Text = "⚠ " + ex.Message + "\n\n클로드가 없는 PC라면 [📋 점검 요청 복사]를 눌러 클로드 앱에 붙여 넣으세요.\n\n— 보낼 숫자 —\n" + lastFacts; SetStatus("⚠ 클로드 점검 실패: " + ex.Message); }
            finally { timer.Dispose(); reviewing = false; }
        }

        void CopyReviewRequest()
        {
            try
            {
                lastFacts = ReviewFacts();
                Clipboard.SetText(SongReview.Prompt(lastFacts, true, txtRvAsk.Text, true));
                SetStatus("✔ 점검 요청을 복사했어요. 클로드 앱·웹(claude.ai) 대화창에 붙여 넣고 보내세요.");
                lblRv.Text = "✔ 복사됨";
            }
            catch (Exception ex) { Msg("복사하지 못했어요: " + ex.Message); }
        }

        void GoReview(string go)
        {
            if (go.StartsWith("작사:") && int.TryParse(go.Substring(3), out int n))
            {
                tabs.SelectedIndex = 1;
                var text = txtLyrics.Text; int pos = 0, k = 0;
                foreach (var line in text.Split('\n'))
                {
                    var tl = line.Trim();
                    if (tl.Length > 0 && !(tl.StartsWith("[") && tl.EndsWith("]")) && ++k == n) { txtLyrics.Focus(); txtLyrics.Select(pos, line.TrimEnd('\r').Length); txtLyrics.ScrollToCaret(); SetStatus($"✏ 가사 {n}번째 줄이에요. 바로 고쳐 쓰세요."); return; }
                    pos += line.Length + 1;
                }
                SetStatus("가사 줄을 찾지 못했어요(가사가 바뀌었나 봐요)."); return;
            }
            if (go == "작곡") { tabs.SelectedIndex = 2; SetStatus("🎹 작곡 탭이에요. 코드 직접 칸·빠르기·키를 바꿔 다시 작곡해 보세요."); return; }
            tabs.SelectedIndex = 0;
            var what = go.StartsWith("편집:") ? go.Substring(3) : "";
            int idx = what.Contains("음정") ? 2 : what.Contains("박자") ? 3 : what.Contains("음색") ? 4 : what.Contains("느낌") ? 1 : what.Contains("잡음") || what.Contains("크기") ? 5 : 0;
            editTabs.SelectedIndex = idx;
            SetStatus($"🎤 '{editTabs.SelectedTab.Text.Trim()}' 칸이에요. 고칠 구간을 파형에서 끌어 고른 뒤 적용하세요. 잘못되면 [↶ 되돌리기].");
        }
    }
}
