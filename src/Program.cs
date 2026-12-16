using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Dandi
{
    static class Program
    {
        public const string Version = "0.4.0";

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--reviewtest") return SelfTest.ReviewTest(args[1], !(args.Length >= 3 && args[2] == "noweb")); // 클로드 점검 실제 시험
            if (args.Length >= 2 && args[0] == "--humantest") return SelfTest.HumanTest(args[1], args.Length >= 3 ? args[2] : "female"); // 사람 목소리 가이드 시험(그래픽카드)
            if (args.Length >= 2 && args[0] == "--acetest") return SelfTest.AceTest(args[1], args.Length >= 3 ? args[2] : "female"); // AI 가수 가이드 시험(그래픽카드)
            if (args.Length >= 2 && args[0] == "--claudetest") // 클로드 작사 한 번 시험
            {
                try
                {
                    var o = new Lyricist.Options { Keywords = "퇴근길, 라면", Mood = "잔잔", Genre = "어쿠스틱", Structure = Lyricist.Structures[0] };
                    var a = ClaudeCli.Ask(ClaudeCli.LyricPrompt(o, ""), ClaudeCli.LyricSystem).Result;
                    System.IO.File.WriteAllText(args[1], a, new System.Text.UTF8Encoding(true)); return 0;
                }
                catch (Exception ex) { System.IO.File.WriteAllText(args[1], "실패: " + (ex.InnerException ?? ex).Message); return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length >= 3 && args[0] == "--shot") // 화면 점검용: 창을 화면 밖에 그려 그림으로 저장
            {
                var f = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ShowInTaskbar = false };
                f.Shown += async (s, e) =>
                {
                    await f.Demo(args[2]); await Task.Delay(800);
                    using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(args[1]); }
                    f.Close();
                };
                Application.Run(f);
                return 0;
            }
            Application.Run(new MainForm());
            return 0;
        }
    }
}
