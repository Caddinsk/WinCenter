using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;

namespace WinCenter
{
    public static class NativeWin32
    {
        public const uint ES_CONTINUOUS        = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED   = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED  = 0x00000002;
        public const uint ES_AWAYMODE_REQUIRED = 0x00000040;

        private const uint POWER_REQUEST_CONTEXT_VERSION       = 0;
        private const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 1;
        private const int PowerRequestDisplayRequired          = 0;
        private const int PowerRequestSystemRequired           = 1;
        private const int PowerRequestAwayModeRequired         = 2;
        private const int PowerRequestExecutionRequired        = 3;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct REASON_CONTEXT
        {
            public uint Version;
            public uint Flags;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string SimpleReasonString;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint SetThreadExecutionState(uint esFlags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT Context);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PowerSetRequest(IntPtr PowerRequest, int RequestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PowerClearRequest(IntPtr PowerRequest, int RequestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("winmm.dll", SetLastError = true)]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll", SetLastError = true)]
        private static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        private const uint SHERB_NOCONFIRMATION = 0x00000001;
        private const uint SHERB_NOPROGRESSUI   = 0x00000002;
        private const uint SHERB_NOSOUND        = 0x00000004;

        public static void BroadcastSettingChange(string area)
        {
            try
            {
                UIntPtr res;
                SendMessageTimeout((IntPtr)0xFFFF, 0x001A, UIntPtr.Zero, area, 0x0002, 1000, out res);
            }
            catch { }
        }

        public static long GetRecycleBinSizeBytes(out long itemCount)
        {
            itemCount = 0;
            try
            {
                var info = new SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBin(null, ref info) == 0)
                {
                    itemCount = info.i64NumItems;
                    return info.i64Size > 0 ? info.i64Size : 0;
                }
            }
            catch { }
            return 0;
        }

        public static bool EmptyRecycleBin()
        {
            try
            {
                uint hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
                return hr == 0;
            }
            catch { return false; }
        }

        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        private static IntPtr _powerReqHandle = IntPtr.Zero;
        private static bool _reqDisplay;
        private static bool _reqSystem;
        private static bool _reqAwayMode;
        private static bool _reqExecution;
        private static bool _hiResTimerActive;

        public static bool IsKeepAwakeActive { get { return _powerReqHandle != IntPtr.Zero || _reqSystem; } }
        public static bool IsHighResTimerActive { get { return _hiResTimerActive; } }

        public static bool AcquireKeepAwake(string reason, bool keepDisplayOn)
        {
            ReleaseKeepAwake();
            bool kernelOk = false;

            try
            {
                var ctx = new REASON_CONTEXT();
                ctx.Version = POWER_REQUEST_CONTEXT_VERSION;
                ctx.Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING;
                ctx.SimpleReasonString = string.IsNullOrEmpty(reason) ? "WinCenter Keep-Awake" : reason;

                IntPtr h = PowerCreateRequest(ref ctx);
                if (h != IntPtr.Zero && h != new IntPtr(-1))
                {
                    _powerReqHandle = h;
                    _reqSystem    = PowerSetRequest(_powerReqHandle, PowerRequestSystemRequired);
                    _reqExecution = PowerSetRequest(_powerReqHandle, PowerRequestExecutionRequired);
                    _reqAwayMode  = PowerSetRequest(_powerReqHandle, PowerRequestAwayModeRequired);
                    if (keepDisplayOn)
                        _reqDisplay = PowerSetRequest(_powerReqHandle, PowerRequestDisplayRequired);
                    kernelOk = (_reqSystem || _reqExecution);
                }
            }
            catch { }

            RefreshKeepAwake(keepDisplayOn);
            return kernelOk;
        }

        public static void RefreshKeepAwake(bool keepDisplayOn)
        {
            uint flags = ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_AWAYMODE_REQUIRED;
            if (keepDisplayOn) flags |= ES_DISPLAY_REQUIRED;
            try
            {
                if (SetThreadExecutionState(flags) == 0)
                {
                    // Fallback without ES_AWAYMODE_REQUIRED on Modern Standby systems if rejected
                    uint fallback = ES_CONTINUOUS | ES_SYSTEM_REQUIRED | (keepDisplayOn ? ES_DISPLAY_REQUIRED : 0);
                    SetThreadExecutionState(fallback);
                }
            }
            catch { }
        }

        public static void ReleaseKeepAwake()
        {
            try
            {
                if (_powerReqHandle != IntPtr.Zero)
                {
                    if (_reqDisplay)   { try { PowerClearRequest(_powerReqHandle, PowerRequestDisplayRequired); } catch { } }
                    if (_reqSystem)    { try { PowerClearRequest(_powerReqHandle, PowerRequestSystemRequired); } catch { } }
                    if (_reqAwayMode)  { try { PowerClearRequest(_powerReqHandle, PowerRequestAwayModeRequired); } catch { } }
                    if (_reqExecution) { try { PowerClearRequest(_powerReqHandle, PowerRequestExecutionRequired); } catch { } }
                    try { CloseHandle(_powerReqHandle); } catch { }
                }
            }
            catch { }
            finally
            {
                _powerReqHandle = IntPtr.Zero;
                _reqDisplay = false;
                _reqSystem = false;
                _reqAwayMode = false;
                _reqExecution = false;
            }

            try { SetThreadExecutionState(ES_CONTINUOUS); } catch { }
        }

        public static void SetHighResolutionTimer(bool enable)
        {
            try
            {
                if (enable && !_hiResTimerActive)
                {
                    if (timeBeginPeriod(1) == 0) _hiResTimerActive = true;
                }
                else if (!enable && _hiResTimerActive)
                {
                    timeEndPeriod(1);
                    _hiResTimerActive = false;
                }
            }
            catch { }
        }

        public static int GetForegroundProcessId()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return 0;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                return (int)pid;
            }
            catch { return 0; }
        }

        public static double TrimWorkingSets(out int trimmedProcesses)
        {
            trimmedProcesses = 0;
            ulong availBefore = GetAvailablePhysBytes();
            int myPid = Process.GetCurrentProcess().Id;

            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4 || p.Id == myPid) continue;
                    if (EmptyWorkingSet(p.Handle)) trimmedProcesses++;
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            ulong availAfter = GetAvailablePhysBytes();
            if (availAfter > availBefore)
                return Math.Round((availAfter - availBefore) / 1048576.0, 0);
            return 0;
        }

        private static ulong GetAvailablePhysBytes()
        {
            var m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            return GlobalMemoryStatusEx(ref m) ? m.ullAvailPhys : 0UL;
        }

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
