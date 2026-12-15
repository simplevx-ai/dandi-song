using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Dandi
{
    /// <summary>WAV 읽기·쓰기 (안에서는 44.1kHz 한 줄(모노) 실수로 다룸)</summary>
    static class Wav
    {
        public const int SR = 44100;

        public static void Write(string path, float[] x, int sr = SR, int channels = 1, float[] right = null)
        {
            using (var fs = File.Create(path)) Write(fs, x, sr, channels, right);
        }

        public static void Write(Stream s, float[] x, int sr = SR, int channels = 1, float[] right = null)
        {
            int n = x.Length;
            var w = new BinaryWriter(s);
            int dataLen = n * 2 * channels;
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + dataLen);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
            w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' }); w.Write(16);
            w.Write((short)1); w.Write((short)channels); w.Write(sr); w.Write(sr * 2 * channels); w.Write((short)(2 * channels)); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(dataLen);
            var buf = new byte[Math.Min(n, 65536) * 2 * channels];
            int pos = 0;
            while (pos < n)
            {
                int cnt = Math.Min(n - pos, buf.Length / (2 * channels)), bi = 0;
                for (int i = 0; i < cnt; i++)
                {
                    short a = ToShort(x[pos + i]); buf[bi++] = (byte)a; buf[bi++] = (byte)(a >> 8);
                    if (channels == 2) { short b = ToShort(right != null ? right[pos + i] : x[pos + i]); buf[bi++] = (byte)b; buf[bi++] = (byte)(b >> 8); }
                }
                w.Write(buf, 0, bi); pos += cnt;
            }
            w.Flush();
        }

        public static short ToShort(float v)
        {
            if (float.IsNaN(v)) v = 0;
            int i = (int)Math.Round(v * 32767f);
            return (short)(i > 32767 ? 32767 : i < -32768 ? -32768 : i);
        }

        /// <summary>WAV 파일을 읽어 44.1kHz 모노로 바꿈 (8/16/24/32비트, 실수형 지원)</summary>
        public static float[] Read(string path)
        {
            var b = File.ReadAllBytes(path);
            if (b.Length < 44 || b[0] != 'R' || b[1] != 'I' || b[8] != 'W') throw new Exception("WAV 파일이 아닙니다. (MP3는 아직 못 읽어요. WAV로 바꿔서 넣어 주세요)");
            int p = 12, fmt = 1, ch = 1, sr = SR, bits = 16, dataPos = -1, dataLen = 0;
            while (p + 8 <= b.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(b, p, 4); int len = BitConverter.ToInt32(b, p + 4);
                if (id == "fmt ") { fmt = BitConverter.ToInt16(b, p + 8); ch = BitConverter.ToInt16(b, p + 10); sr = BitConverter.ToInt32(b, p + 12); bits = BitConverter.ToInt16(b, p + 22); if (fmt == -2 && len >= 40) fmt = BitConverter.ToInt16(b, p + 32); }
                else if (id == "data") { dataPos = p + 8; dataLen = Math.Min(len, b.Length - dataPos); break; }
                p += 8 + len + (len & 1);
            }
            if (dataPos < 0) throw new Exception("WAV 안에 소리 부분이 없습니다.");
            int bps = bits / 8, frames = dataLen / (bps * ch);
            var x = new float[frames];
            for (int i = 0; i < frames; i++)
            {
                double sum = 0;
                for (int c = 0; c < ch; c++)
                {
                    int o = dataPos + (i * ch + c) * bps; double v;
                    if (fmt == 3 && bits == 32) v = BitConverter.ToSingle(b, o);
                    else if (bits == 16) v = BitConverter.ToInt16(b, o) / 32768.0;
                    else if (bits == 24) v = ((b[o] | (b[o + 1] << 8) | ((sbyte)b[o + 2] << 16))) / 8388608.0;
                    else if (bits == 32) v = BitConverter.ToInt32(b, o) / 2147483648.0;
                    else v = (b[o] - 128) / 128.0;
                    sum += v;
                }
                x[i] = (float)(sum / ch);
            }
            return sr == SR ? x : Resample(x, sr, SR);
        }

        public static float[] Resample(float[] x, int from, int to)
        {
            if (from == to) return x;
            double r = (double)from / to; int n = (int)(x.Length / r);
            var y = new float[n];
            // 내릴 때는 간단히 거르기(평균)로 겹침 소리 줄임
            float[] src = x;
            if (from > to)
            {
                int k = (int)Math.Ceiling(r); src = new float[x.Length]; double acc = 0;
                for (int i = 0; i < x.Length; i++) { acc += x[i]; if (i >= k) acc -= x[i - k]; src[i] = (float)(acc / Math.Min(i + 1, k)); }
            }
            for (int i = 0; i < n; i++) y[i] = Dsp.Interp(src, i * r);
            return y;
        }
    }

    // ───────────────────────── 윈도우 기본 소리 장치(winmm) ─────────────────────────
    static class WinMM
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEFORMATEX { public short wFormatTag, nChannels; public int nSamplesPerSec, nAvgBytesPerSec; public short nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEHDR { public IntPtr lpData; public int dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public int dwFlags, dwLoops; public IntPtr lpNext, reserved; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WAVEINCAPS { public short wMid, wPid; public int vDriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname; public int dwFormats; public short wChannels, wReserved1; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MMTIME { public int wType; public int u; public int pad; }
        public const int WHDR_DONE = 1, TIME_SAMPLES = 2, WAVE_MAPPER = -1;

        [DllImport("winmm.dll")] public static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] public static extern int waveInGetDevCaps(IntPtr id, ref WAVEINCAPS caps, int size);
        [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInStop(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] public static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveOutClose(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveOutGetPosition(IntPtr h, ref MMTIME t, int size);

        public static WAVEFORMATEX Fmt(int ch) => new WAVEFORMATEX { wFormatTag = 1, nChannels = (short)ch, nSamplesPerSec = Wav.SR, nAvgBytesPerSec = Wav.SR * 2 * ch, nBlockAlign = (short)(2 * ch), wBitsPerSample = 16 };

        public static List<string> InputDevices()
        {
            var l = new List<string>();
            int n = waveInGetNumDevs();
            for (int i = 0; i < n; i++)
            {
                var c = new WAVEINCAPS();
                l.Add(waveInGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(c)) == 0 ? c.szPname : "마이크 " + (i + 1));
            }
            return l;
        }
    }

    /// <summary>마이크 녹음 (버퍼를 돌려 쓰고, 다 찬 것을 따로 도는 줄에서 꺼냄)</summary>
    class Recorder : IDisposable
    {
        IntPtr h; IntPtr[] hdrs; Thread th; volatile bool running;
        readonly List<short> data = new List<short>(Wav.SR * 60);
        readonly object lk = new object();
        public volatile float Level; // 최근 소리 크기(0~1)
        const int BUFS = 8, BUFLEN = 4410; // 0.1초씩
        int hdrSize = Marshal.SizeOf(typeof(WinMM.WAVEHDR));

        public bool Start(int device, out string err)
        {
            err = null;
            var f = WinMM.Fmt(1);
            int r = WinMM.waveInOpen(out h, device, ref f, IntPtr.Zero, IntPtr.Zero, 0);
            if (r != 0) { err = "마이크를 열 수 없습니다 (코드 " + r + "). 윈도우 설정 → 개인 정보 → 마이크에서 '데스크톱 앱 허용'을 켜 주세요."; h = IntPtr.Zero; return false; }
            hdrs = new IntPtr[BUFS];
            for (int i = 0; i < BUFS; i++)
            {
                var hd = new WinMM.WAVEHDR { lpData = Marshal.AllocHGlobal(BUFLEN * 2), dwBufferLength = BUFLEN * 2 };
                hdrs[i] = Marshal.AllocHGlobal(hdrSize); Marshal.StructureToPtr(hd, hdrs[i], false);
                WinMM.waveInPrepareHeader(h, hdrs[i], hdrSize); WinMM.waveInAddBuffer(h, hdrs[i], hdrSize);
            }
            running = true;
            WinMM.waveInStart(h);
            th = new Thread(Loop) { IsBackground = true }; th.Start();
            return true;
        }

        void Loop()
        {
            var tmp = new short[BUFLEN];
            int flagsOff = (int)Marshal.OffsetOf(typeof(WinMM.WAVEHDR), "dwFlags");
            while (running)
            {
                bool any = false;
                foreach (var p in hdrs)
                {
                    if ((Marshal.ReadInt32(p, flagsOff) & WinMM.WHDR_DONE) == 0) continue;
                    var hd = (WinMM.WAVEHDR)Marshal.PtrToStructure(p, typeof(WinMM.WAVEHDR));
                    int n = hd.dwBytesRecorded / 2;
                    if (n > 0)
                    {
                        Marshal.Copy(hd.lpData, tmp, 0, n);
                        int pk = 0; for (int i = 0; i < n; i++) { int a = Math.Abs((int)tmp[i]); if (a > pk) pk = a; }
                        Level = pk / 32768f;
                        lock (lk) for (int i = 0; i < n; i++) data.Add(tmp[i]);
                    }
                    if (!running) break;
                    WinMM.waveInUnprepareHeader(h, p, hdrSize);
                    hd.dwFlags = 0; hd.dwBytesRecorded = 0; Marshal.StructureToPtr(hd, p, false);
                    WinMM.waveInPrepareHeader(h, p, hdrSize); WinMM.waveInAddBuffer(h, p, hdrSize);
                    any = true;
                }
                if (!any) Thread.Sleep(10);
            }
        }

        public double Seconds { get { lock (lk) return data.Count / (double)Wav.SR; } }

        public float[] Stop()
        {
            if (h == IntPtr.Zero) return new float[0];
            running = false; th?.Join(500);
            WinMM.waveInReset(h);
            // 마지막 조각까지 담기
            int flagsOff = (int)Marshal.OffsetOf(typeof(WinMM.WAVEHDR), "dwFlags");
            foreach (var p in hdrs)
            {
                var hd = (WinMM.WAVEHDR)Marshal.PtrToStructure(p, typeof(WinMM.WAVEHDR));
                if ((hd.dwFlags & WinMM.WHDR_DONE) != 0 && hd.dwBytesRecorded > 0)
                { var tmp = new short[hd.dwBytesRecorded / 2]; Marshal.Copy(hd.lpData, tmp, 0, tmp.Length); lock (lk) data.AddRange(tmp); }
                WinMM.waveInUnprepareHeader(h, p, hdrSize);
                Marshal.FreeHGlobal(hd.lpData); Marshal.FreeHGlobal(p);
            }
            WinMM.waveInClose(h); h = IntPtr.Zero;
            float[] x; lock (lk) { x = new float[data.Count]; for (int i = 0; i < x.Length; i++) x[i] = data[i] / 32768f; data.Clear(); }
            return x;
        }

        public void Dispose() { if (h != IntPtr.Zero) Stop(); }
    }

    /// <summary>소리 재생 (한 번에 통째로 넘기고, 지금 위치를 물어볼 수 있음)</summary>
    class Player : IDisposable
    {
        IntPtr h, hdr, buf; int total; int hdrSize = Marshal.SizeOf(typeof(WinMM.WAVEHDR));
        public int StartSample { get; private set; }
        public bool Playing => h != IntPtr.Zero && Position < total;

        public bool Play(float[] x, int startSample, out string err, float[] right = null)
        {
            Stop(); err = null;
            StartSample = Math.Max(0, Math.Min(startSample, x.Length));
            total = x.Length - StartSample;
            if (total <= 0) { err = "들을 소리가 없습니다."; return false; }
            var f = WinMM.Fmt(2);
            int r = WinMM.waveOutOpen(out h, WinMM.WAVE_MAPPER, ref f, IntPtr.Zero, IntPtr.Zero, 0);
            if (r != 0) { err = "스피커를 열 수 없습니다 (코드 " + r + ")."; h = IntPtr.Zero; return false; }
            var s = new short[total * 2];
            for (int i = 0; i < total; i++) { s[2 * i] = Wav.ToShort(x[StartSample + i]); s[2 * i + 1] = Wav.ToShort(right != null ? right[StartSample + i] : x[StartSample + i]); }
            buf = Marshal.AllocHGlobal(s.Length * 2); Marshal.Copy(s, 0, buf, s.Length);
            var hd = new WinMM.WAVEHDR { lpData = buf, dwBufferLength = s.Length * 2 };
            hdr = Marshal.AllocHGlobal(hdrSize); Marshal.StructureToPtr(hd, hdr, false);
            WinMM.waveOutPrepareHeader(h, hdr, hdrSize); WinMM.waveOutWrite(h, hdr, hdrSize);
            return true;
        }

        /// <summary>재생 중에 앞으로 나올 소리를 바꿈(녹음 중 반주·가이드 켜고 끄기). 0.15초 뒤부터 반영</summary>
        public void Rewrite(float[] x)
        {
            if (h == IntPtr.Zero || x == null) return;
            int from = Math.Min(total, Position + Wav.SR * 15 / 100), n = total - from; if (n <= 0) return;
            var s = new short[n * 2];
            for (int i = 0; i < n; i++) { int k = StartSample + from + i; short v = k < x.Length ? Wav.ToShort(x[k]) : (short)0; s[2 * i] = v; s[2 * i + 1] = v; }
            Marshal.Copy(s, 0, buf + from * 4, s.Length);
        }

        /// <summary>재생 시작부터 몇 번째 소리까지 나갔는지</summary>
        public int Position
        {
            get
            {
                if (h == IntPtr.Zero) return 0;
                var t = new WinMM.MMTIME { wType = WinMM.TIME_SAMPLES };
                WinMM.waveOutGetPosition(h, ref t, Marshal.SizeOf(t));
                return t.wType == WinMM.TIME_SAMPLES ? t.u : 0;
            }
        }

        public void Stop()
        {
            if (h == IntPtr.Zero) return;
            WinMM.waveOutReset(h); WinMM.waveOutUnprepareHeader(h, hdr, hdrSize); WinMM.waveOutClose(h);
            Marshal.FreeHGlobal(hdr); Marshal.FreeHGlobal(buf); h = IntPtr.Zero;
        }

        public void Dispose() => Stop();
    }
}
