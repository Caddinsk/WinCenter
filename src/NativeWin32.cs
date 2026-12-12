using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;

namespace WinCenter
{
    public static class NativeWin32
    {
        public const uint ES_CONTINUOUS      = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED = 0x00000001;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint SetThreadExecutionState(uint esFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        public static void TurnOffMonitors()
        {
            SendMessage((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)2);
        }

        // Core Audio COM Interop (deterministic Mute / Unmute)
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), ComImport]
        private class MMDeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int NotImpl1();
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out int pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private static IAudioEndpointVolume GetVolumeControl()
        {
            var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
            IMMDevice dev;
            enumerator.GetDefaultAudioEndpoint(0, 1, out dev);
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o;
            dev.Activate(ref iid, 23, IntPtr.Zero, out o);
            return (IAudioEndpointVolume)o;
        }

        public static bool GetMute()
        {
            try
            {
                bool muted;
                GetVolumeControl().GetMute(out muted);
                return muted;
            }
            catch { return false; }
        }

        public static void SetMute(bool mute)
        {
            try { GetVolumeControl().SetMute(mute, Guid.Empty); }
            catch { }
        }

        // Fast native IPv4 TCP Established connections via iphlpapi.dll (< 2ms)
        private const int AF_INET = 2;
        private const int TCP_TABLE_OWNER_PID_ALL = 5;

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint state;
            public uint localAddr;
            public uint localPort;
            public uint remoteAddr;
            public uint remotePort;
            public int owningPid;
        }

        public struct TcpConnRow
        {
            public int Pid;
            public string RemoteIp;
            public int RemotePort;
            public int LocalPort;
        }

        private static int SwapPort(uint port)
        {
            return (int)(((port & 0xFF) << 8) | ((port & 0xFF00) >> 8));
        }

        public static List<TcpConnRow> GetEstablishedTcpConnections()
        {
            var list = new List<TcpConnRow>();
            int bufSize = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref bufSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
            if (bufSize <= 0) return list;

            IntPtr buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                uint res = GetExtendedTcpTable(buf, ref bufSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
                if (res != 0) return list;

                int count = Marshal.ReadInt32(buf);
                IntPtr rowPtr = new IntPtr(buf.ToInt64() + 4);
                int rowSize = Marshal.SizeOf(typeof(MIB_TCPROW_OWNER_PID));

                for (int i = 0; i < count; i++)
                {
                    var row = (MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(MIB_TCPROW_OWNER_PID));
                    rowPtr = new IntPtr(rowPtr.ToInt64() + rowSize);

                    // state 5 == MIB_TCP_STATE_ESTAB
                    if (row.state != 5) continue;
                    string ip = new IPAddress(row.remoteAddr).ToString();
                    if (ip == "127.0.0.1" || ip == "0.0.0.0") continue;

                    list.Add(new TcpConnRow
                    {
                        Pid = row.owningPid,
                        RemoteIp = ip,
                        RemotePort = SwapPort(row.remotePort),
                        LocalPort = SwapPort(row.localPort)
                    });
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(buf); }
            return list;
        }

        // Fast native GlobalMemoryStatusEx (zero WMI overhead!)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        public static void GetMemoryGB(out double usedGB, out double totalGB)
        {
            var m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(ref m))
            {
                totalGB = Math.Round(m.ullTotalPhys / 1073741824.0, 1);
                usedGB = Math.Round((m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0, 1);
                return;
            }
            usedGB = 0;
            totalGB = 0;
        }
    }
}
