using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Dandi
{
    /// <summary>녹음 모양(파형) 보기 + 마우스로 구간 고르기 + 음 높이 선</summary>
    class WaveView : Control
    {
        float[] data = new float[0]; float[] mins, maxs; const int BLK = 256;
        public PitchTrack Track; public bool ShowPitch = true;
        public double GridBpm = 0; public double GridStartSec = 0;
        public int SelStart = -1, SelEnd = -1, Playhead = -1, Cursor0 = 0;
        public double ViewStart = 0, ViewEnd = 1; // 0~1 비율
        public event Action SelectionChanged;
        bool dragging; int dragFrom;
        static readonly Color Navy = Color.FromArgb(0x16, 0x28, 0x48), Mint = Color.FromArgb(0x64, 0xE2, 0xC8);

        public WaveView()
        {
            DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Color.FromArgb(0x10, 0x1C, 0x33); Cursor = Cursors.IBeam;
        }

        public float[] Data
        {
            get => data;
            set
            {
                data = value ?? new float[0];
                int nb = data.Length / BLK + 1; mins = new float[nb]; maxs = new float[nb];
                for (int b = 0; b < nb; b++)
                {
                    float mn = 0, mx = 0; int e = Math.Min(data.Length, (b + 1) * BLK);
                    for (int i = b * BLK; i < e; i++) { if (data[i] < mn) mn = data[i]; if (data[i] > mx) mx = data[i]; }
                    mins[b] = mn; maxs[b] = mx;
                }
                if (SelEnd > data.Length) SelEnd = data.Length; if (SelStart >= SelEnd) SelStart = SelEnd = -1;
                Invalidate();
            }
        }
        public bool HasSel => SelStart >= 0 && SelEnd > SelStart + 400;
        public void ClearSel() { SelStart = SelEnd = -1; Invalidate(); SelectionChanged?.Invoke(); }
        public void SetSel(int a, int b) { SelStart = Math.Max(0, a); SelEnd = Math.Min(data.Length, b); Invalidate(); SelectionChanged?.Invoke(); }

        int Total => Math.Max(1, data.Length);
        double S0 => ViewStart * Total; double S1 => ViewEnd * Total;
        float XOf(double sample) => (float)((sample - S0) / Math.Max(1, S1 - S0) * Width);
        int SampleAt(int x) => (int)Math.Max(0, Math.Min(Total, S0 + x / (double)Math.Max(1, Width) * (S1 - S0)));

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            if (e.Button != MouseButtons.Left || data.Length == 0) return;
            dragging = true; dragFrom = SampleAt(e.X); Cursor0 = dragFrom; SelStart = SelEnd = -1; Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            int s = SampleAt(e.X); SelStart = Math.Min(s, dragFrom); SelEnd = Math.Max(s, dragFrom); Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging) return; dragging = false;
            if (!HasSel) SelStart = SelEnd = -1;
            Invalidate(); SelectionChanged?.Invoke();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e); if (data.Length == 0) return;
            double span = ViewEnd - ViewStart, at = ViewStart + span * e.X / Math.Max(1, Width);
            if ((ModifierKeys & Keys.Shift) != 0) { double d = -Math.Sign(e.Delta) * span * 0.15; Pan(d); return; }
            double ns = Math.Max(0.002, Math.Min(1, span * (e.Delta > 0 ? 0.75 : 1.33)));
            ViewStart = at - (at - ViewStart) * ns / span; ViewEnd = ViewStart + ns;
            if (ViewStart < 0) { ViewEnd -= ViewStart; ViewStart = 0; } if (ViewEnd > 1) { ViewStart -= ViewEnd - 1; ViewEnd = 1; }
            ViewStart = Math.Max(0, ViewStart); Invalidate();
        }
        public void Pan(double d) { double span = ViewEnd - ViewStart; ViewStart = Math.Max(0, Math.Min(1 - span, ViewStart + d)); ViewEnd = ViewStart + span; Invalidate(); }
        public void ZoomAll() { ViewStart = 0; ViewEnd = 1; Invalidate(); }
        public void ZoomSel() { if (!HasSel) return; ViewStart = Math.Max(0, (SelStart - (SelEnd - SelStart) * 0.1) / Total); ViewEnd = Math.Min(1, (SelEnd + (SelEnd - SelStart) * 0.1) / Total); Invalidate(); }

        protected override void OnPaint(PaintEventArgs pe)
        {
            var g = pe.Graphics; g.Clear(BackColor);
            int W = Width, H = Height, mid = H / 2;
            using (var f = new Font("Malgun Gothic", 9f))
            {
                if (data.Length == 0)
                {
                    TextRenderer.DrawText(g, "아직 녹음이 없습니다.  [● 녹음]을 누르고 노래를 부르거나, [열기]로 WAV 파일을 넣으세요.", new Font("Malgun Gothic", 11f), new Rectangle(0, 0, W, H), Color.FromArgb(0xB0, 0xC4, 0xDE), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
                // 시간 눈금
                double secs = (S1 - S0) / Wav.SR, step = secs > 120 ? 10 : secs > 40 ? 5 : secs > 12 ? 1 : secs > 4 ? 0.5 : 0.1;
                using (var pen = new Pen(Color.FromArgb(0x24, 0x36, 0x55)))
                    for (double t = Math.Ceiling(S0 / Wav.SR / step) * step; t * Wav.SR < S1; t += step)
                    {
                        float x = XOf(t * Wav.SR); g.DrawLine(pen, x, 0, x, H);
                        TextRenderer.DrawText(g, FormatTime(t), f, new Point((int)x + 2, H - 16), Color.FromArgb(0x7A, 0x8C, 0xA8));
                    }
                // 박자 칸
                if (GridBpm > 0)
                {
                    double beat = 60.0 / GridBpm * Wav.SR; int k0 = (int)Math.Floor((S0 - GridStartSec * Wav.SR) / beat);
                    if ((S1 - S0) / beat < 400)
                        using (var pb = new Pen(Color.FromArgb(70, Mint)) { DashStyle = DashStyle.Dot })
                        using (var pbar = new Pen(Color.FromArgb(120, Mint)))
                            for (int k = k0; GridStartSec * Wav.SR + k * beat < S1; k++)
                            { float x = XOf(GridStartSec * Wav.SR + k * beat); g.DrawLine(((k % 4) + 4) % 4 == 0 ? pbar : pb, x, 0, x, 10 + (((k % 4) + 4) % 4 == 0 ? 8 : 0)); }
                }
                // 선택
                if (HasSel || (dragging && SelEnd > SelStart))
                    using (var b = new SolidBrush(Color.FromArgb(70, 0x26, 0x71, 0xD9))) g.FillRectangle(b, XOf(SelStart), 0, Math.Max(1, XOf(SelEnd) - XOf(SelStart)), H);
                // 파형
                using (var pen = new Pen(Mint))
                {
                    double spp = (S1 - S0) / W;
                    for (int x = 0; x < W; x++)
                    {
                        double a = S0 + x * spp, b = a + spp; float mn = 0, mx = 0;
                        if (spp >= BLK) { for (int k = (int)(a / BLK); k <= (int)(b / BLK) && k < mins.Length; k++) { if (mins[k] < mn) mn = mins[k]; if (maxs[k] > mx) mx = maxs[k]; } }
                        else { for (int i = (int)a; i <= (int)b && i < data.Length; i++) { if (i < 0) continue; if (data[i] < mn) mn = data[i]; if (data[i] > mx) mx = data[i]; } }
                        float y1 = mid - mx * (mid - 4), y2 = mid - mn * (mid - 4);
                        g.DrawLine(pen, x, y1, x, Math.Max(y1 + 1, y2));
                    }
                }
                // 음 높이 선
                if (ShowPitch && Track != null)
                {
                    double lo = 99, hi = 0;
                    for (int i = 0; i < Track.Frames; i++) if (Track.F0[i] > 0) { double m = Dsp.Midi(Track.F0[i]); lo = Math.Min(lo, m); hi = Math.Max(hi, m); }
                    if (hi > lo)
                    {
                        lo = Math.Floor(lo) - 1; hi = Math.Ceiling(hi) + 1;
                        Func<double, float> Y = m => (float)(H - 20 - (m - lo) / (hi - lo) * (H - 34));
                        using (var pn = new Pen(Color.FromArgb(40, 255, 255, 255)))
                            for (int m = (int)lo; m <= hi; m++) if (m % 12 == 0 || (hi - lo) < 25) { float y = Y(m); g.DrawLine(pn, 0, y, W, y); if (m % 12 == 0 || (hi - lo) < 14) TextRenderer.DrawText(g, Dsp.NoteName(m), f, new Point(2, (int)y - 8), Color.FromArgb(0x90, 0xA4, 0xC0)); }
                        using (var pp = new Pen(Color.FromArgb(0xFF, 0xC8, 0x57), 2f))
                        {
                            PointF? last = null;
                            int f0 = Math.Max(0, (int)(S0 / PitchTrack.Hop)), f1 = Math.Min(Track.Frames - 1, (int)(S1 / PitchTrack.Hop) + 1);
                            int stepF = Math.Max(1, (f1 - f0) / (W * 2));
                            for (int i = f0; i <= f1; i += stepF)
                            {
                                if (Track.F0[i] <= 0) { last = null; continue; }
                                var p = new PointF(XOf(i * PitchTrack.Hop), Y(Dsp.Midi(Track.F0[i])));
                                if (last != null) g.DrawLine(pp, last.Value, p); last = p;
                            }
                        }
                    }
                }
                // 재생 위치
                int ph = Playhead >= 0 ? Playhead : Cursor0;
                using (var pr = new Pen(Playhead >= 0 ? Color.OrangeRed : Color.FromArgb(160, 255, 255, 255), 2)) { float x = XOf(ph); g.DrawLine(pr, x, 0, x, H); }
                if (ViewEnd - ViewStart < 0.999)
                    TextRenderer.DrawText(g, $"확대 {1 / (ViewEnd - ViewStart):0.#}배  (휠: 확대·축소, Shift+휠: 옆으로)", f, new Point(W - 290, 4), Color.FromArgb(0xB0, 0xC4, 0xDE));
            }
        }

        public static string FormatTime(double sec) { int m = (int)(sec / 60); double s = sec - m * 60; return m + ":" + s.ToString(s < 10 ? "0.0" : "00.0").PadLeft(4, '0'); }
    }
}
