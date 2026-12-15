using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Dandi
{
    /// <summary>
    /// 마이크·헤드셋을 꽂거나 뺄 때 알아차리기.
    /// 윈도우 소리 장치 알림(IMMNotificationClient)을 받고, 혹시 못 받을 때를 위해 창의 WM_DEVICECHANGE도 같이 씀.
    /// 알림이 오면 지금 켜진(연결된) 장치 목록을 다시 읽어 전과 비교함.
    /// </summary>
    public class DeviceWatcher : IDisposable
    {
        public class Dev { public string Id, Name; public bool Capture; }

        public event Action Changed;          // 어느 줄에서든 불림 → 받는 쪽이 화면 줄로 넘김
        IMMDeviceEnumerator en; Client client;
        public bool Listening { get; private set; }
        public string Error { get; private set; }

        public DeviceWatcher()
        {
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                client = new Client(this);
                Listening = en.RegisterEndpointNotificationCallback(client) == 0;
            }
            catch (Exception ex) { Error = ex.Message; en = null; }
        }

        void Fire() { try { Changed?.Invoke(); } catch { } }

        /// <summary>지금 연결돼 켜진 소리 장치(마이크·스피커/이어폰)</summary>
        public List<Dev> Active()
        {
            var l = new List<Dev>();
            if (en == null) return l;
            foreach (int flow in new[] { 1, 0 }) // 1 = 녹음(마이크), 0 = 재생(스피커·이어폰)
            {
                try
                {
                    if (en.EnumAudioEndpoints(flow, 1 /*ACTIVE*/, out var col) != 0 || col == null) continue;
                    col.GetCount(out int n);
                    for (int i = 0; i < n; i++)
                    {
                        if (col.Item(i, out var d) != 0 || d == null) continue;
                        d.GetId(out string id);
                        l.Add(new Dev { Id = id, Name = FriendlyName(d) ?? "이름 없는 장치", Capture = flow == 1 });
                        Marshal.ReleaseComObject(d);
                    }
                    Marshal.ReleaseComObject(col);
                }
                catch { }
            }
            return l;
        }

        static string FriendlyName(IMMDevice d)
        {
            try
            {
                if (d.OpenPropertyStore(0, out var ps) != 0 || ps == null) return null;
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                var v = new PROPVARIANT(); string s = null;
                if (ps.GetValue(ref key, out v) == 0 && v.vt == 31 && v.p != IntPtr.Zero) s = Marshal.PtrToStringUni(v.p);
                PropVariantClear(ref v); Marshal.ReleaseComObject(ps);
                return s;
            }
            catch { return null; }
        }

        /// <summary>전·후 목록을 비교해 알림 글을 만듦 (시험하기 쉽게 따로 뺌)</summary>
        public static List<string> Describe(IEnumerable<Dev> before, IEnumerable<Dev> after)
        {
            var b = before.ToDictionary(d => d.Id); var a = after.ToDictionary(d => d.Id); var msgs = new List<string>();
            foreach (var d in after.Where(d => !b.ContainsKey(d.Id)))
                msgs.Add(d.Capture ? "🎤 마이크 연결됨: " + d.Name : "🎧 스피커·이어폰 연결됨: " + d.Name);
            foreach (var d in before.Where(d => !a.ContainsKey(d.Id)))
                msgs.Add(d.Capture ? "🔌 마이크 빠짐: " + d.Name : "🔌 스피커·이어폰 빠짐: " + d.Name);
            return msgs;
        }

        /// <summary>winmm 마이크 이름(31자에서 잘림)과 윈도우 장치 이름을 맞춰 몇 번째 마이크인지 찾음. 못 찾으면 -1</summary>
        public static int MatchIndex(IList<string> waveNames, string friendly)
        {
            if (string.IsNullOrEmpty(friendly)) return -1;
            for (int i = 0; i < waveNames.Count; i++)
            {
                var w = (waveNames[i] ?? "").Trim(); if (w.Length < 3) continue;
                if (friendly.StartsWith(w, StringComparison.OrdinalIgnoreCase) || w.StartsWith(friendly, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        public static string Summary(List<Dev> l)
        {
            var mic = l.Where(d => d.Capture).Select(d => d.Name).ToList(); var spk = l.Where(d => !d.Capture).Select(d => d.Name).ToList();
            return "🎤 연결된 마이크: " + (mic.Count > 0 ? string.Join(", ", mic) : "없음") + "     🎧 소리 나오는 곳: " + (spk.Count > 0 ? string.Join(", ", spk) : "없음");
        }

        public void Dispose()
        {
            try { if (en != null && Listening) en.UnregisterEndpointNotificationCallback(client); } catch { }
            Listening = false;
            try { if (en != null) Marshal.ReleaseComObject(en); } catch { }
            en = null;
        }

        // ───── 윈도우 소리 장치(Core Audio) 연결 ─────
        [ComVisible(true)] public sealed class Client : IMMNotificationClient
        {
            readonly DeviceWatcher w; internal Client(DeviceWatcher w) { this.w = w; }
            public void OnDeviceStateChanged(string id, int state) => w.Fire();
            public void OnDeviceAdded(string id) => w.Fire();
            public void OnDeviceRemoved(string id) => w.Fire();
            public void OnDefaultDeviceChanged(int flow, int role, string id) { }
            public void OnPropertyValueChanged(string id, PROPERTYKEY key) { }
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

        [StructLayout(LayoutKind.Sequential)] public struct PROPERTYKEY { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public short vt, r1, r2, r3; public IntPtr p, p2; }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int i, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT v);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT v);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMMNotificationClient
        {
            void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int newState);
            void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            void OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
        }
    }
}
