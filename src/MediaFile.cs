using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Dandi
{
    /// <summary>v0.3.0: 폰 녹음 파일(mp3·m4a·aac·wma·wav·flac 등) 열기 — 윈도우 기본 Media Foundation으로 풀고, 안 되면 ffmpeg(있을 때만)</summary>
    static class MediaFile
    {
        public const string Filter = "노래 파일 (mp3·m4a·wav·aac·wma·flac·ogg·mp4)|*.mp3;*.m4a;*.wav;*.aac;*.wma;*.flac;*.ogg;*.opus;*.mp4;*.3gp;*.amr|모든 파일|*.*";

        /// <summary>모노 44.1kHz로 읽기. 실패하면 쉬운 말로 된 예외</summary>
        public static float[] Read(string path)
        {
            if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase)) { try { return Wav.Read(path); } catch { } }
            string err1 = null;
            try { var x = ReadMF(path); if (x.Length > 0) return x; } catch (Exception ex) { err1 = ex.Message; }
            var ff = FindFfmpeg();
            if (ff != null) { try { return ReadFfmpeg(ff, path); } catch (Exception ex) { err1 = (err1 == null ? "" : err1 + " / ") + ex.Message; } }
            throw new Exception("이 노래 파일을 열 수 없어요(" + Path.GetExtension(path) + "). mp3·m4a·wav로 바꿔서 다시 넣어 보세요." + (err1 != null ? "\n(자세히: " + err1 + ")" : ""));
        }

        // ───── Media Foundation ─────
        static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00AA00389B71"), MFAudioFormat_Float = new Guid("00000003-0000-0010-8000-00AA00389B71"),
            MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        const int FIRST_AUDIO = unchecked((int)0xFFFFFFFD), ALL_STREAMS = unchecked((int)0xFFFFFFFE), EOS = 0x2;

        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFShutdown();
        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateMediaType(out IMFMediaType t);
        [DllImport("mfreadwrite.dll", ExactSpelling = true)] static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attr, out IMFSourceReader r);

        public static float[] ReadMF(string path)
        {
            Marshal.ThrowExceptionForHR(MFStartup(0x00020070, 0));
            IMFSourceReader rd = null; IMFMediaType want = null, got = null;
            try
            {
                Marshal.ThrowExceptionForHR(MFCreateSourceReaderFromURL(path, IntPtr.Zero, out rd));
                rd.SetStreamSelection(ALL_STREAMS, false); Marshal.ThrowExceptionForHR(rd.SetStreamSelection(FIRST_AUDIO, true));
                Marshal.ThrowExceptionForHR(MFCreateMediaType(out want));
                want.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio); want.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_Float);
                Marshal.ThrowExceptionForHR(rd.SetCurrentMediaType(FIRST_AUDIO, IntPtr.Zero, want));
                Marshal.ThrowExceptionForHR(rd.GetCurrentMediaType(FIRST_AUDIO, out got));
                got.GetUINT32(MF_MT_AUDIO_NUM_CHANNELS, out int ch); got.GetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, out int sr);
                if (ch <= 0 || sr <= 0) throw new Exception("소리 형식을 알 수 없어요");
                var mono = new System.Collections.Generic.List<float>(sr * 60);
                while (true)
                {
                    Marshal.ThrowExceptionForHR(rd.ReadSample(FIRST_AUDIO, 0, out _, out int flags, out _, out IMFSample smp));
                    if (smp != null)
                    {
                        smp.ConvertToContiguousBuffer(out IMFMediaBuffer buf);
                        buf.Lock(out IntPtr p, out _, out int len);
                        int n = len / 4; var f = new float[n]; Marshal.Copy(p, f, 0, n);
                        buf.Unlock(); Marshal.ReleaseComObject(buf); Marshal.ReleaseComObject(smp);
                        for (int i = 0; i + ch <= n; i += ch) { float s = 0; for (int c = 0; c < ch; c++) s += f[i + c]; mono.Add(s / ch); }
                    }
                    if ((flags & EOS) != 0) break;
                }
                var x = mono.ToArray();
                return sr == Wav.SR ? x : Wav.Resample(x, sr, Wav.SR);
            }
            finally
            {
                if (got != null) Marshal.ReleaseComObject(got); if (want != null) Marshal.ReleaseComObject(want); if (rd != null) Marshal.ReleaseComObject(rd);
                MFShutdown();
            }
        }

        // ───── ffmpeg (깔려 있을 때만) ─────
        static string FindFfmpeg()
        {
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { var p = Path.Combine(d.Trim(), "ffmpeg.exe"); if (d.Trim().Length > 0 && File.Exists(p)) return p; } catch { }
            }
            return null;
        }
        static float[] ReadFfmpeg(string ff, string path)
        {
            var psi = new ProcessStartInfo(ff, "-v error -i \"" + path + "\" -f f32le -ac 1 -ar " + Wav.SR + " -") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = Process.Start(psi))
            using (var ms = new MemoryStream())
            {
                var errTask = p.StandardError.ReadToEndAsync();
                p.StandardOutput.BaseStream.CopyTo(ms); p.WaitForExit();
                if (p.ExitCode != 0 || ms.Length < 4) throw new Exception("ffmpeg: " + errTask.Result.Trim());
                var b = ms.ToArray(); var x = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, x, 0, x.Length * 4); return x;
            }
        }

        // ───── COM 정의 (쓰지 않는 칸은 자리만) ─────
        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSourceReader
        {
            [PreserveSig] int GetStreamSelection(int idx, out bool sel);
            [PreserveSig] int SetStreamSelection(int idx, bool sel);
            [PreserveSig] int GetNativeMediaType(int idx, int typeIdx, out IMFMediaType t);
            [PreserveSig] int GetCurrentMediaType(int idx, out IMFMediaType t);
            [PreserveSig] int SetCurrentMediaType(int idx, IntPtr reserved, IMFMediaType t);
            [PreserveSig] int SetCurrentPosition(ref Guid fmt, IntPtr pos);
            [PreserveSig] int ReadSample(int idx, int ctl, out int actual, out int flags, out long ts, out IMFSample s);
        }

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out int v);
            void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
            void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64(); void SetDouble();
            [PreserveSig] int SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPStruct)] Guid v);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSample
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
            void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64();
            void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer b);
        }

        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr p, out int max, out int cur);
            [PreserveSig] int Unlock();
        }
    }
}
