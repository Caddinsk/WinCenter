using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace WinCenter
{
    public class StartupItemModel
    {
        public string Name { get; set; }
        public string StatusLabel { get; set; }
        public bool IsEnabled { get; set; }
        public string Source { get; set; }
        public string Kind { get; set; }
        public string Signature { get; set; }
        public string Command { get; set; }
        public string ExePath { get; set; }
        public string MetaKey { get; set; }
    }

    public class ProcessItemModel
    {
        public string Name { get; set; }
        public int PID { get; set; }
        public double RamMB { get; set; }
        public double CpuSec { get; set; }
        public string Path { get; set; }
    }

    public class NetworkItemModel : INotifyPropertyChanged
    {
        private string _domain = "…";
        public string ProcessName { get; set; }
        public int PID { get; set; }
        public string RemoteAddress { get; set; }
        public int RemotePort { get; set; }
        public string Path { get; set; }

        public string Domain
        {
            get { return _domain; }
            set
            {
                if (_domain != value)
                {
                    _domain = value;
                    var handler = PropertyChanged;
                    if (handler != null) handler(this, new PropertyChangedEventArgs("Domain"));
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class CleanupPreviewModel
    {
        public long TempBytes;
        public long RecycleBytes;
        public long RecycleItems;
        public long ShaderBytes;
        public long ThumbBytes;
    }

    public class DiskInfoModel
    {
        public string Name { get; set; }
        public double SizeGB { get; set; }
        public double FreeGB { get; set; }
        public int UsedPercent { get; set; }
    }

    public class AppConfig
    {
        public int CpuCapIndex = 1;
        public bool AutoMonitorOff = true;
        public bool AutoIdle = true;
        public bool WaitDisk = true;
        public bool AutoMute = false;
        public bool PreventHibernate = true;
        public bool RequireStart = true;
        public bool AnimateBg = true;
        public int EndActionIndex = 0;
        public int IdleMinIndex = 1;
        public int ThresholdIndex = 1;
        public bool PerfKeepAwake = true;
        public bool PerfKeepDisplay = false;
        public bool PerfTrimRam = true;
        public bool PerfBoostForeground = true;
        public bool PerfLowLatency = true;
        public bool PerfDnd = true;
        public int PerfProfileIndex = 0;
        public int PerfPriorityIndex = 0;
        public int PingHostIndex = 0;
        public string HeavyAppsList = DefaultHeavyApps;
        public bool CleanTemp = true;
        public bool CleanRecycle = true;
        public bool CleanShaders = true;
        public bool CleanThumbs = true;
        public bool DndActiveByApp = false;
        public int DndPrevToast = -1;
        public int DndPrevNocToast = -1;
        public int DndPrevNocSound = -1;
        public string OriginalPlanGuid = "";
        public string LastSessionText = "";
        public string LastPerfSessionText = "";

        public const string DefaultHeavyApps = "chrome,msedge,firefox,opera,brave,Discord,Spotify,EpicGamesLauncher,EADesktop,Battle.net,OneDrive,Teams,Slack,Notion";
    }

    public static class SystemServices
    {
        public const string GUID_BALANCED      = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string GUID_HIGH_PERF     = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string GUID_POWER_SAVER   = "a1841308-3541-4fab-bc81-f71556f20b4a";
        public const string GUID_ULTIMATE_PERF = "e9a42b02-d5df-448d-aa00-03f14749eb61";

        private const string SUB_USB          = "2a737441-1930-4402-8d77-b2bebba308a3";
        private const string USB_SUSPEND      = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";
        private const string UNATTEND_SLEEP   = "7bc4a2f9-d8fc-4469-b07b-33eb785aaca0";
        private const string CP_MIN_CORES     = "0cc5b647-c1df-4637-891a-dec35c318583";

        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinCenter");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string ConfigFile { get { return Path.Combine(DataDir, "config.ini"); } }

        public static AppConfig LoadConfig()
        {
            var cfg = new AppConfig();
            if (!File.Exists(ConfigFile)) return cfg;
            try
            {
                foreach (string line in File.ReadAllLines(ConfigFile, Encoding.UTF8))
                {
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    string k = line.Substring(0, idx).Trim();
                    string v = line.Substring(idx + 1).Trim();
                    int iv; bool bv;
                    if (k == "CpuCapIndex" && int.TryParse(v, out iv)) cfg.CpuCapIndex = iv;
                    else if (k == "AutoMonitorOff" && bool.TryParse(v, out bv)) cfg.AutoMonitorOff = bv;
                    else if (k == "AutoIdle" && bool.TryParse(v, out bv)) cfg.AutoIdle = bv;
                    else if (k == "WaitDisk" && bool.TryParse(v, out bv)) cfg.WaitDisk = bv;
                    else if (k == "AutoMute" && bool.TryParse(v, out bv)) cfg.AutoMute = bv;
                    else if (k == "PreventHibernate" && bool.TryParse(v, out bv)) cfg.PreventHibernate = bv;
                    else if (k == "RequireStart" && bool.TryParse(v, out bv)) cfg.RequireStart = bv;
                    else if (k == "AnimateBg" && bool.TryParse(v, out bv)) cfg.AnimateBg = bv;
                    else if (k == "EndActionIndex" && int.TryParse(v, out iv)) cfg.EndActionIndex = iv;
                    else if (k == "IdleMinIndex" && int.TryParse(v, out iv)) cfg.IdleMinIndex = iv;
                    else if (k == "ThresholdIndex" && int.TryParse(v, out iv)) cfg.ThresholdIndex = iv;
                    else if (k == "PerfKeepAwake" && bool.TryParse(v, out bv)) cfg.PerfKeepAwake = bv;
                    else if (k == "PerfKeepDisplay" && bool.TryParse(v, out bv)) cfg.PerfKeepDisplay = bv;
                    else if (k == "PerfTrimRam" && bool.TryParse(v, out bv)) cfg.PerfTrimRam = bv;
                    else if (k == "PerfBoostForeground" && bool.TryParse(v, out bv)) cfg.PerfBoostForeground = bv;
                    else if (k == "PerfLowLatency" && bool.TryParse(v, out bv)) cfg.PerfLowLatency = bv;
                    else if (k == "PerfDnd" && bool.TryParse(v, out bv)) cfg.PerfDnd = bv;
                    else if (k == "PerfProfileIndex" && int.TryParse(v, out iv)) cfg.PerfProfileIndex = iv;
                    else if (k == "PerfPriorityIndex" && int.TryParse(v, out iv)) cfg.PerfPriorityIndex = iv;
                    else if (k == "PingHostIndex" && int.TryParse(v, out iv)) cfg.PingHostIndex = iv;
                    else if (k == "HeavyAppsList") cfg.HeavyAppsList = v;
                    else if (k == "CleanTemp" && bool.TryParse(v, out bv)) cfg.CleanTemp = bv;
                    else if (k == "CleanRecycle" && bool.TryParse(v, out bv)) cfg.CleanRecycle = bv;
                    else if (k == "CleanShaders" && bool.TryParse(v, out bv)) cfg.CleanShaders = bv;
                    else if (k == "CleanThumbs" && bool.TryParse(v, out bv)) cfg.CleanThumbs = bv;
                    else if (k == "DndActiveByApp" && bool.TryParse(v, out bv)) cfg.DndActiveByApp = bv;
                    else if (k == "DndPrevToast" && int.TryParse(v, out iv)) cfg.DndPrevToast = iv;
                    else if (k == "DndPrevNocToast" && int.TryParse(v, out iv)) cfg.DndPrevNocToast = iv;
                    else if (k == "DndPrevNocSound" && int.TryParse(v, out iv)) cfg.DndPrevNocSound = iv;
                    else if (k == "OriginalPlanGuid") cfg.OriginalPlanGuid = v;
                    else if (k == "LastSessionText") cfg.LastSessionText = v;
                    else if (k == "LastPerfSessionText") cfg.LastPerfSessionText = v;
                }
            }
            catch { }
            return cfg;
        }

        public static void SaveConfig(AppConfig cfg)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("CpuCapIndex=" + cfg.CpuCapIndex);
                sb.AppendLine("AutoMonitorOff=" + cfg.AutoMonitorOff);
                sb.AppendLine("AutoIdle=" + cfg.AutoIdle);
                sb.AppendLine("WaitDisk=" + cfg.WaitDisk);
                sb.AppendLine("AutoMute=" + cfg.AutoMute);
                sb.AppendLine("PreventHibernate=" + cfg.PreventHibernate);
                sb.AppendLine("RequireStart=" + cfg.RequireStart);
                sb.AppendLine("AnimateBg=" + cfg.AnimateBg);
                sb.AppendLine("EndActionIndex=" + cfg.EndActionIndex);
                sb.AppendLine("IdleMinIndex=" + cfg.IdleMinIndex);
                sb.AppendLine("ThresholdIndex=" + cfg.ThresholdIndex);
                sb.AppendLine("PerfKeepAwake=" + cfg.PerfKeepAwake);
                sb.AppendLine("PerfKeepDisplay=" + cfg.PerfKeepDisplay);
                sb.AppendLine("PerfTrimRam=" + cfg.PerfTrimRam);
                sb.AppendLine("PerfBoostForeground=" + cfg.PerfBoostForeground);
                sb.AppendLine("PerfLowLatency=" + cfg.PerfLowLatency);
                sb.AppendLine("PerfDnd=" + cfg.PerfDnd);
                sb.AppendLine("PerfProfileIndex=" + cfg.PerfProfileIndex);
                sb.AppendLine("PerfPriorityIndex=" + cfg.PerfPriorityIndex);
                sb.AppendLine("PingHostIndex=" + cfg.PingHostIndex);
                sb.AppendLine("HeavyAppsList=" + (cfg.HeavyAppsList ?? AppConfig.DefaultHeavyApps));
                sb.AppendLine("CleanTemp=" + cfg.CleanTemp);
                sb.AppendLine("CleanRecycle=" + cfg.CleanRecycle);
                sb.AppendLine("CleanShaders=" + cfg.CleanShaders);
                sb.AppendLine("CleanThumbs=" + cfg.CleanThumbs);
                sb.AppendLine("DndActiveByApp=" + cfg.DndActiveByApp);
                sb.AppendLine("DndPrevToast=" + cfg.DndPrevToast);
                sb.AppendLine("DndPrevNocToast=" + cfg.DndPrevNocToast);
                sb.AppendLine("DndPrevNocSound=" + cfg.DndPrevNocSound);
                sb.AppendLine("OriginalPlanGuid=" + (cfg.OriginalPlanGuid ?? ""));
                sb.AppendLine("LastSessionText=" + (cfg.LastSessionText ?? ""));
                sb.AppendLine("LastPerfSessionText=" + (cfg.LastPerfSessionText ?? ""));
                File.WriteAllText(ConfigFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static string RunHidden(string fileName, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(fileName, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    return output ?? "";
                }
            }
            catch { return ""; }
        }

        public static string GetActivePowerPlanGuid()
        {
            string txt = RunHidden("powercfg.exe", "/getactivescheme");
            var m = Regex.Match(txt, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : GUID_BALANCED;
        }

        public static void SetPowerPlan(string guid)
        {
            if (!string.IsNullOrEmpty(guid)) RunHidden("powercfg.exe", "/setactive " + guid);
        }

        public static void EnforceNoSleepOnPlan(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return;
            // Enforce zero sleep, zero hibernate, zero hybrid sleep, and zero unattended sleep on both AC and DC
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_SLEEP STANDBYIDLE 0");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_SLEEP STANDBYIDLE 0");
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_SLEEP HIBERNATEIDLE 0");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_SLEEP HIBERNATEIDLE 0");
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_SLEEP HYBRIDSLEEP 0");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_SLEEP HYBRIDSLEEP 0");
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_SLEEP " + UNATTEND_SLEEP + " 0");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_SLEEP " + UNATTEND_SLEEP + " 0");
        }

        public static string EnsureDownloadPowerPlan(int cpuCap)
        {
            string list = RunHidden("powercfg.exe", "/list");
            var m = Regex.Match(list, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})[^\r\n]*Modo Download", RegexOptions.IgnoreCase);
            string guid = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";

            if (string.IsNullOrEmpty(guid))
            {
                string dup = RunHidden("powercfg.exe", "/duplicatescheme " + GUID_POWER_SAVER);
                var dm = Regex.Match(dup, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                if (dm.Success)
                {
                    guid = dm.Groups[1].Value.ToLowerInvariant();
                    RunHidden("powercfg.exe", "/changename " + guid + " \"Modo Download (Economico)\" \"Baixo consumo para downloads com monitores desligados\"");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMIN 5");
                    RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMIN 5");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMAX " + cpuCap);
                    RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMAX " + cpuCap);
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PERFBOOSTMODE 0");
                    RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PROCESSOR PERFBOOSTMODE 0");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_VIDEO VIDEOIDLE 60");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PCIEXPRESS ASPM 2");
                    EnforceNoSleepOnPlan(guid);
                }
                else
                {
                    guid = GUID_POWER_SAVER;
                }
            }
            return guid;
        }

        public static void SetDownloadCpuCap(string downloadGuid, int percent)
        {
            RunHidden("powercfg.exe", "/setacvalueindex " + downloadGuid + " SUB_PROCESSOR PROCTHROTTLEMAX " + percent);
            RunHidden("powercfg.exe", "/setdcvalueindex " + downloadGuid + " SUB_PROCESSOR PROCTHROTTLEMAX " + percent);
            if (GetActivePowerPlanGuid() == downloadGuid.ToLowerInvariant())
                SetPowerPlan(downloadGuid);
        }

        public static string EnsureMaxPerfPowerPlan(int profileIndex)
        {
            string list = RunHidden("powercfg.exe", "/list");
            var m = Regex.Match(list, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})[^\r\n]*Modo Desempenho", RegexOptions.IgnoreCase);
            string guid = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";

            if (string.IsNullOrEmpty(guid))
            {
                string[] bases = new[] { GUID_ULTIMATE_PERF, GUID_HIGH_PERF, GUID_BALANCED };
                foreach (string baseGuid in bases)
                {
                    string dup = RunHidden("powercfg.exe", "/duplicatescheme " + baseGuid);
                    var dm = Regex.Match(dup, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                    if (dm.Success)
                    {
                        guid = dm.Groups[1].Value.ToLowerInvariant();
                        RunHidden("powercfg.exe", "/changename " + guid + " \"Modo Desempenho (WinCenter)\" \"Desempenho maximo sem economia de CPU, PCIe, disco ou USB\"");
                        break;
                    }
                }
                if (string.IsNullOrEmpty(guid)) guid = GUID_HIGH_PERF;
                ConfigureMaxPerfPowerPlan(guid, profileIndex, true);
            }
            return guid;
        }

        public static void ConfigureMaxPerfPowerPlan(string guid, int profileIndex, bool preventSleep)
        {
            if (string.IsNullOrEmpty(guid)) return;

            int minCpu = (profileIndex == 1) ? 95 : 100;
            int maxCpu = (profileIndex == 1) ? 99 : 100;
            int boost  = (profileIndex == 1) ? 0 : 2; // 2 = Aggressive Turbo Boost, 0 = Disabled (99% cool max)

            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMIN " + minCpu);
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMIN " + minCpu);
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMAX " + maxCpu);
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMAX " + maxCpu);
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PERFBOOSTMODE " + boost);
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PROCESSOR PERFBOOSTMODE " + boost);

            // Disable Core Parking (100% cores unparked), PCIe ASPM Off, Disk Idle Off, USB Selective Suspend Off
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR " + CP_MIN_CORES + " 100");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PROCESSOR " + CP_MIN_CORES + " 100");
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PCIEXPRESS ASPM 0");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_PCIEXPRESS ASPM 0");
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_DISK DISKIDLE 0");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " SUB_DISK DISKIDLE 0");
            RunHidden("powercfg.exe", "/setacvalueindex " + guid + " " + SUB_USB + " " + USB_SUSPEND + " 0");
            RunHidden("powercfg.exe", "/setdcvalueindex " + guid + " " + SUB_USB + " " + USB_SUSPEND + " 0");

            if (preventSleep)
                EnforceNoSleepOnPlan(guid);
        }

        public static bool GetGameModeEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar"))
                {
                    if (k == null) return true;
                    object v = k.GetValue("AllowAutoGameMode");
                    if (v == null) return true;
                    return Convert.ToInt32(v) != 0;
                }
            }
            catch { return true; }
        }

        public static void SetGameModeEnabled(bool enabled)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\GameBar"))
                {
                    if (k != null)
                        k.SetValue("AllowAutoGameMode", enabled ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        public static string GetPlanDisplayName(string guid, string downloadGuid, int cpuCap, string maxPerfGuid)
        {
            string g = (guid ?? "").ToLowerInvariant();
            if (!string.IsNullOrEmpty(maxPerfGuid) && g == maxPerfGuid.ToLowerInvariant())
                return "Desempenho Máx";
            if (g == (downloadGuid ?? "").ToLowerInvariant() || g == GUID_POWER_SAVER)
                return string.Format("Econômico ({0}%)", cpuCap);
            if (g == GUID_BALANCED) return "Equilibrado";
            if (g == GUID_HIGH_PERF) return "Alto Desempenho";
            if (g == GUID_ULTIMATE_PERF) return "Desempenho Máx";

            // Try to read friendly name from powercfg /list
            string list = RunHidden("powercfg.exe", "/list");
            var m = Regex.Match(list, Regex.Escape(g) + @"\s+\(([^)]+)\)", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string n = m.Groups[1].Value.Trim();
                if (n.Length > 18) n = n.Substring(0, 18) + "…";
                return n;
            }
            return "Normal";
        }

        public static long GetTotalRxBytes()
        {
            long total = 0;
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    {
                        total += n.GetIPv4Statistics().BytesReceived;
                    }
                }
            }
            catch { }
            return total;
        }

        public static string FormatBytes(double bytes)
        {
            if (bytes >= 1073741824.0) return string.Format("{0:N2} GB", bytes / 1073741824.0);
            if (bytes >= 1048576.0)    return string.Format("{0:N1} MB", bytes / 1048576.0);
            if (bytes >= 1024.0)       return string.Format("{0:N0} KB", bytes / 1024.0);
            return "0 MB";
        }

        public static string ExtractExePath(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return "";
            string c = Environment.ExpandEnvironmentVariables(cmd.Trim());
            var m1 = Regex.Match(c, "^\"([^\"]+)\"");
            if (m1.Success) return m1.Groups[1].Value;
            var m2 = Regex.Match(c, @"^([^\s]+\.(exe|bat|cmd|vbs|ps1|msc|lnk))", RegexOptions.IgnoreCase);
            if (m2.Success) return m2.Groups[1].Value;
            return c.Split(' ')[0];
        }

        public static string GetSignatureLabel(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return "—";
            try
            {
                var cert = X509Certificate.CreateFromSignedFile(filePath);
                if (cert != null)
                {
                    var m = Regex.Match(cert.Subject, @"CN=([^,]+)");
                    string cn = m.Success ? m.Groups[1].Value.Trim('"') : "Assinado";
                    if (cn.Length > 20) cn = cn.Substring(0, 20) + "…";
                    return "✓ " + cn;
                }
            }
            catch { }
            return "⚠ Não assinado";
        }

        public static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "");
            }
        }

        private static bool IsStartupApprovedEnabled(RegistryKey root, string subKey, string name)
        {
            try
            {
                using (var k = root.OpenSubKey(subKey))
                {
                    if (k == null) return true;
                    var bytes = k.GetValue(name) as byte[];
                    if (bytes != null && bytes.Length >= 1) return (bytes[0] & 1) == 0;
                }
            }
            catch { }
            return true;
        }

        public static List<StartupItemModel> GetStartupItems()
        {
            var items = new List<StartupItemModel>();

            // 1. HKCU Run
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k != null)
                    {
                        foreach (string name in k.GetValueNames())
                        {
                            string cmd = Convert.ToString(k.GetValue(name) ?? "");
                            string exe = ExtractExePath(cmd);
                            bool en = IsStartupApprovedEnabled(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", name);
                            items.Add(new StartupItemModel
                            {
                                Name = name,
                                IsEnabled = en,
                                StatusLabel = en ? "● Ativo" : "○ Desativado",
                                Source = "Registro (Usuário)",
                                Kind = "HKCU_Run",
                                Signature = GetSignatureLabel(exe),
                                Command = cmd,
                                ExePath = exe,
                                MetaKey = @"Software\Microsoft\Windows\CurrentVersion\Run"
                            });
                        }
                    }
                }
            }
            catch { }

            // 2. HKLM Run & WOW6432Node Run
            string[][] hklmPairs = new string[][] {
                new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "Registro (Sistema)" },
                new[] { @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", "Registro (32-bit)" }
            };
            foreach (var pair in hklmPairs)
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(pair[0]))
                    {
                        if (k == null) continue;
                        foreach (string name in k.GetValueNames())
                        {
                            string cmd = Convert.ToString(k.GetValue(name) ?? "");
                            string exe = ExtractExePath(cmd);
                            bool en = IsStartupApprovedEnabled(Registry.LocalMachine, pair[1], name);
                            items.Add(new StartupItemModel
                            {
                                Name = name,
                                IsEnabled = en,
                                StatusLabel = en ? "● Ativo" : "○ Desativado",
                                Source = pair[2],
                                Kind = "HKLM_Run",
                                Signature = GetSignatureLabel(exe),
                                Command = cmd,
                                ExePath = exe,
                                MetaKey = pair[0]
                            });
                        }
                    }
                }
                catch { }
            }

            // 3. Startup Folders
            string[][] folders = new string[][] {
                new[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Pasta (Usuário)", "Folder_User" },
                new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Pasta (Sistema)", "Folder_Sys" }
            };
            foreach (var f in folders)
            {
                if (string.IsNullOrEmpty(f[0]) || !Directory.Exists(f[0])) continue;
                try
                {
                    foreach (string file in Directory.GetFiles(f[0]))
                    {
                        if (Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        items.Add(new StartupItemModel
                        {
                            Name = Path.GetFileNameWithoutExtension(file),
                            IsEnabled = true,
                            StatusLabel = "● Ativo",
                            Source = f[1],
                            Kind = f[2],
                            Signature = GetSignatureLabel(file),
                            Command = file,
                            ExePath = file,
                            MetaKey = file
                        });
                    }
                }
                catch { }
            }

            // 4. UWP / Store Startup Tasks
            try
            {
                const string uwpBase = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
                using (var root = Registry.CurrentUser.OpenSubKey(uwpBase))
                {
                    if (root != null)
                    {
                        foreach (string pkg in root.GetSubKeyNames())
                        {
                            using (var pkgKey = root.OpenSubKey(pkg))
                            {
                                if (pkgKey == null) continue;
                                foreach (string task in pkgKey.GetSubKeyNames())
                                {
                                    using (var tk = pkgKey.OpenSubKey(task))
                                    {
                                        if (tk == null) continue;
                                        object stObj = tk.GetValue("State");
                                        if (stObj == null) continue;
                                        int st = Convert.ToInt32(stObj);
                                        bool en = (st == 2);
                                        items.Add(new StartupItemModel
                                        {
                                            Name = task,
                                            IsEnabled = en,
                                            StatusLabel = en ? "● Ativo" : "○ Desativado",
                                            Source = "App Windows",
                                            Kind = "UWP",
                                            Signature = "✓ Store / MSIX",
                                            Command = pkg.Split('_')[0],
                                            ExePath = "",
                                            MetaKey = uwpBase + "\\" + pkg + "\\" + task
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            return items;
        }

        public static string ToggleStartupItem(StartupItemModel item)
        {
            if (item == null) return "Selecione um item.";
            try
            {
                if (item.Kind == "HKCU_Run")
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"))
                    {
                        byte[] data = new byte[12];
                        data[0] = (byte)(item.IsEnabled ? 3 : 2);
                        k.SetValue(item.Name, data, RegistryValueKind.Binary);
                    }
                    return item.IsEnabled ? ("'" + item.Name + "' desativado.") : ("'" + item.Name + "' ativado.");
                }
                if (item.Kind == "UWP")
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(item.MetaKey, true))
                    {
                        if (k != null)
                        {
                            k.SetValue("State", item.IsEnabled ? 0 : 2, RegistryValueKind.DWord);
                            return item.IsEnabled ? ("'" + item.Name + "' desativado.") : ("'" + item.Name + "' ativado.");
                        }
                    }
                }
                return "Item de sistema requer executar como Administrador.";
            }
            catch { return "Sem permissão para alterar este item."; }
        }

        public static string RemoveStartupItem(StartupItemModel item)
        {
            if (item == null) return "Selecione um item.";
            try
            {
                if (item.Kind == "HKCU_Run")
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(item.MetaKey, true))
                    {
                        if (k != null) k.DeleteValue(item.Name, false);
                    }
                    return "'" + item.Name + "' removido.";
                }
                if (item.Kind == "Folder_User" && File.Exists(item.MetaKey))
                {
                    File.Delete(item.MetaKey);
                    return "'" + item.Name + "' removido.";
                }
                return "Use Ativar/Desativar para Apps Windows ou Admin para itens de sistema.";
            }
            catch (Exception ex) { return "Erro: " + ex.Message; }
        }

        public static List<ProcessItemModel> GetProcesses()
        {
            var list = new List<ProcessItemModel>();
            foreach (var p in Process.GetProcesses())
            {
                string path = "";
                double cpu = 0;
                double ram = 0;
                try { ram = Math.Round(p.WorkingSet64 / 1048576.0, 1); } catch { }
                try { cpu = Math.Round(p.TotalProcessorTime.TotalSeconds, 1); } catch { }
                try { path = p.MainModule.FileName; } catch { }
                list.Add(new ProcessItemModel { Name = p.ProcessName, PID = p.Id, RamMB = ram, CpuSec = cpu, Path = path });
            }
            return list;
        }

        public static List<NetworkItemModel> GetActiveNetworkItems()
        {
            var procMap = new Dictionary<int, ProcessItemModel>();
            foreach (var p in GetProcesses()) procMap[p.PID] = p;

            var list = new List<NetworkItemModel>();
            foreach (var c in NativeWin32.GetEstablishedTcpConnections())
            {
                ProcessItemModel pm;
                procMap.TryGetValue(c.Pid, out pm);
                string cachedDom = GetCachedDomain(c.RemoteIp);
                list.Add(new NetworkItemModel
                {
                    ProcessName = pm != null ? pm.Name : ("Sistema (" + c.Pid + ")"),
                    PID = c.Pid,
                    RemoteAddress = c.RemoteIp,
                    RemotePort = c.RemotePort,
                    Domain = cachedDom ?? "…",
                    Path = pm != null ? pm.Path : ""
                });
            }
            list.Sort((a, b) => string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        // =====================================================================
        // REVERSE DNS CACHE (IP -> DOMAIN / SERVICE)
        // =====================================================================
        private static readonly object _dnsLock = new object();
        private static readonly Dictionary<string, string> _dnsCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string GetCachedDomain(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return "—";
            lock (_dnsLock)
            {
                string val;
                if (_dnsCache.TryGetValue(ip, out val)) return val;
            }
            if (IsPrivateIp(ip)) return "Rede local (LAN)";
            return null;
        }

        private static bool IsPrivateIp(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return false;
            if (ip.StartsWith("10.") || ip.StartsWith("192.168.") || ip.StartsWith("169.254.")) return true;
            if (ip.StartsWith("172."))
            {
                string[] parts = ip.Split('.');
                int second;
                if (parts.Length >= 2 && int.TryParse(parts[1], out second) && second >= 16 && second <= 31)
                    return true;
            }
            return false;
        }

        public static string ResolveDomainCached(string ip)
        {
            string cached = GetCachedDomain(ip);
            if (cached != null) return cached;

            string resolved = "—";
            try
            {
                IPAddress addr;
                if (IPAddress.TryParse(ip, out addr))
                {
                    var iar = Dns.BeginGetHostEntry(addr, null, null);
                    if (iar.AsyncWaitHandle.WaitOne(1600, false))
                    {
                        var entry = Dns.EndGetHostEntry(iar);
                        if (entry != null && !string.IsNullOrEmpty(entry.HostName) && !entry.HostName.Equals(ip, StringComparison.OrdinalIgnoreCase))
                        {
                            resolved = FormatFriendlyHost(entry.HostName);
                        }
                    }
                }
            }
            catch { }

            if (resolved == "—")
                resolved = GuessKnownServiceByIp(ip);

            lock (_dnsLock)
            {
                _dnsCache[ip] = resolved;
            }
            return resolved;
        }

        private static string GuessKnownServiceByIp(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return "—";
            if (ip.StartsWith("172.217.") || ip.StartsWith("142.250.") || ip.StartsWith("142.251.") || ip.StartsWith("216.58."))
                return "Google (sem PTR)";
            if (ip.StartsWith("162.159.") || ip.StartsWith("104.16.") || ip.StartsWith("104.17.") || ip.StartsWith("104.18.") || ip.StartsWith("104.19.") || ip.StartsWith("172.64.") || ip.StartsWith("172.67."))
                return "Cloudflare Edge";
            if (ip.StartsWith("155.133.") || ip.StartsWith("162.254."))
                return "Steam / Valve";
            if (ip.StartsWith("140.82."))
                return "GitHub";
            if (ip.StartsWith("20.") || ip.StartsWith("40.") || ip.StartsWith("13.107."))
                return "Microsoft / Azure";
            if (ip.StartsWith("35.186.") || ip.StartsWith("34."))
                return "Google Cloud";
            return "—";
        }

        private static string FormatFriendlyHost(string host)
        {
            string h = (host ?? "").Trim().TrimEnd('.');
            if (h.Length == 0) return "—";
            string low = h.ToLowerInvariant();
            if (low.EndsWith(".1e100.net")) return "Google · " + h;
            if (low.EndsWith(".googleusercontent.com")) return "Google Cloud · " + h;
            if (low.EndsWith(".akamaitechnologies.com") || low.EndsWith(".deploy.static.akamaitechnologies.com")) return "Akamai CDN · " + h;
            if (low.EndsWith(".cloudfront.net")) return "AWS CloudFront · " + h;
            if (low.EndsWith(".amazonaws.com")) return "Amazon AWS · " + h;
            if (low.EndsWith(".fbcdn.net") || low.EndsWith(".facebook.com")) return "Meta · " + h;
            if (low.EndsWith(".msedge.net") || low.EndsWith(".microsoft.com") || low.EndsWith(".windows.com")) return "Microsoft · " + h;
            if (low.EndsWith(".cloudflare.com") || low.EndsWith(".cloudflare-dns.com") || low == "one.one.one.one") return "Cloudflare · " + h;
            if (low.EndsWith(".valve.net") || low.EndsWith(".steampowered.com") || low.EndsWith(".steamcontent.com")) return "Steam / Valve · " + h;
            if (low.EndsWith(".discord.gg") || low.EndsWith(".discordapp.com") || low.EndsWith(".discord.media")) return "Discord · " + h;
            if (low.EndsWith(".fastly.net")) return "Fastly CDN · " + h;
            if (low.EndsWith(".github.com") || low.EndsWith(".githubusercontent.com")) return "GitHub · " + h;
            return h;
        }

        // =====================================================================
        // DO NOT DISTURB / FOCUS ASSIST (WINDOWS 10 & 11 SAFE & REVERSIBLE)
        // =====================================================================
        private const string PUSH_NOTIF_KEY = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
        private const string NOTIF_SET_KEY  = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

        private static int ReadRegDwordOrMinusOne(string subKey, string valueName)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(subKey))
                {
                    if (k == null) return -1;
                    object v = k.GetValue(valueName);
                    if (v == null) return -1;
                    return Convert.ToInt32(v);
                }
            }
            catch { return -1; }
        }

        private static void WriteOrRestoreRegDword(string subKey, string valueName, int prevVal)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(subKey))
                {
                    if (k == null) return;
                    if (prevVal < 0)
                        k.SetValue(valueName, 1, RegistryValueKind.DWord);
                    else
                        k.SetValue(valueName, prevVal, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        public static void EnableDoNotDisturb(AppConfig cfg)
        {
            try
            {
                if (!cfg.DndActiveByApp)
                {
                    cfg.DndPrevToast    = ReadRegDwordOrMinusOne(PUSH_NOTIF_KEY, "ToastEnabled");
                    cfg.DndPrevNocToast = ReadRegDwordOrMinusOne(NOTIF_SET_KEY, "NOC_GLOBAL_SETTING_TOASTS_ENABLED");
                    cfg.DndPrevNocSound = ReadRegDwordOrMinusOne(NOTIF_SET_KEY, "NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND");
                    cfg.DndActiveByApp  = true;
                    SaveConfig(cfg);
                }

                using (var k1 = Registry.CurrentUser.CreateSubKey(PUSH_NOTIF_KEY))
                {
                    if (k1 != null) k1.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
                }
                using (var k2 = Registry.CurrentUser.CreateSubKey(NOTIF_SET_KEY))
                {
                    if (k2 != null)
                    {
                        k2.SetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED", 0, RegistryValueKind.DWord);
                        k2.SetValue("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND", 0, RegistryValueKind.DWord);
                    }
                }
                NativeWin32.BroadcastSettingChange("Policy");
            }
            catch { }
        }

        public static void RestoreDoNotDisturb(AppConfig cfg)
        {
            if (cfg == null || !cfg.DndActiveByApp) return;
            try
            {
                WriteOrRestoreRegDword(PUSH_NOTIF_KEY, "ToastEnabled", cfg.DndPrevToast);
                WriteOrRestoreRegDword(NOTIF_SET_KEY, "NOC_GLOBAL_SETTING_TOASTS_ENABLED", cfg.DndPrevNocToast);
                WriteOrRestoreRegDword(NOTIF_SET_KEY, "NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND", cfg.DndPrevNocSound);
                cfg.DndActiveByApp = false;
                SaveConfig(cfg);
                NativeWin32.BroadcastSettingChange("Policy");
            }
            catch { }
        }

        // =====================================================================
        // HEAVY APPS FOCUS CLOSER (CONFIGURABLE)
        // =====================================================================
        private static readonly HashSet<string> ProtectedProcNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "smss", "csrss", "wininit", "services", "lsass", "svchost",
            "dwm", "explorer", "WinCenter", "audiodg", "winlogon", "fontdrvhost", "sihost", "ctfmon"
        };

        public static List<string> ParseHeavyAppsList(string csv)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(csv)) return result;
            foreach (string raw in csv.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = raw.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - 4).Trim();
                if (name.Length == 0 || ProtectedProcNames.Contains(name)) continue;
                if (seen.Add(name)) result.Add(name);
            }
            return result;
        }

        public static int CountRunningHeavyApps(List<string> appNames)
        {
            if (appNames == null || appNames.Count == 0) return 0;
            var targets = new HashSet<string>(appNames, StringComparer.OrdinalIgnoreCase);
            var runningUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (targets.Contains(p.ProcessName)) runningUnique.Add(p.ProcessName);
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return runningUnique.Count;
        }

        public static Dictionary<string, double> GetRunningHeavyAppsRamMB(List<string> appNames)
        {
            var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (appNames == null || appNames.Count == 0) return map;
            var targets = new HashSet<string>(appNames, StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (targets.Contains(p.ProcessName))
                        {
                            double mb = p.WorkingSet64 / 1048576.0;
                            double cur;
                            map.TryGetValue(p.ProcessName, out cur);
                            map[p.ProcessName] = cur + mb;
                        }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return map;
        }

        public static void CloseHeavyApps(List<string> appNames, out int closedApps, out int closedProcs, out double freedMB)
        {
            closedApps = 0;
            closedProcs = 0;
            freedMB = 0;
            if (appNames == null || appNames.Count == 0) return;

            var targets = new HashSet<string>(appNames, StringComparer.OrdinalIgnoreCase);
            var matched = new List<Process>();
            var uniqueClosed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            double ramBefore, totalRam;
            NativeWin32.GetMemoryGB(out ramBefore, out totalRam);

            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!ProtectedProcNames.Contains(p.ProcessName) && targets.Contains(p.ProcessName))
                    {
                        matched.Add(p);
                        try { p.CloseMainWindow(); } catch { }
                    }
                    else
                    {
                        p.Dispose();
                    }
                }
                catch { try { p.Dispose(); } catch { } }
            }

            if (matched.Count == 0) return;
            Thread.Sleep(650);

            foreach (var p in matched)
            {
                try
                {
                    string name = p.ProcessName;
                    if (!p.HasExited)
                    {
                        try { p.Kill(); p.WaitForExit(1200); } catch { }
                    }
                    if (p.HasExited)
                    {
                        closedProcs++;
                        uniqueClosed.Add(name);
                    }
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            closedApps = uniqueClosed.Count;
            Thread.Sleep(200);
            double ramAfter;
            NativeWin32.GetMemoryGB(out ramAfter, out totalRam);
            if (ramBefore > ramAfter)
                freedMB = Math.Round((ramBefore - ramAfter) * 1024.0, 0);
        }

        public static List<DiskInfoModel> GetDisks()
        {
            var list = new List<DiskInfoModel>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                    double sz = Math.Round(d.TotalSize / 1073741824.0, 0);
                    double fr = Math.Round(d.AvailableFreeSpace / 1073741824.0, 1);
                    int pct = d.TotalSize > 0 ? (int)Math.Round(((double)(d.TotalSize - d.AvailableFreeSpace) / d.TotalSize) * 100.0) : 0;
                    list.Add(new DiskInfoModel { Name = d.Name.TrimEnd('\\'), SizeGB = sz, FreeGB = fr, UsedPercent = pct });
                }
                catch { }
            }
            return list;
        }

        private static string[] GetShaderCacheDirs()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new[]
            {
                Path.Combine(local, "D3DSCache"),
                Path.Combine(local, @"NVIDIA\DXCache"),
                Path.Combine(local, @"AMD\DxCache"),
                Path.Combine(local, @"Intel\ShaderCache")
            };
        }

        private static string GetExplorerCacheDir()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, @"Microsoft\Windows\Explorer");
        }

        public static CleanupPreviewModel ScanCleanupSizes()
        {
            var m = new CleanupPreviewModel();
            try { m.TempBytes = GetDirSize(Path.GetTempPath()); } catch { }
            try { m.RecycleBytes = NativeWin32.GetRecycleBinSizeBytes(out m.RecycleItems); } catch { }

            foreach (string dir in GetShaderCacheDirs())
            {
                if (Directory.Exists(dir)) m.ShaderBytes += GetDirSize(dir);
            }

            try
            {
                string expDir = GetExplorerCacheDir();
                if (Directory.Exists(expDir))
                {
                    foreach (string f in Directory.GetFiles(expDir, "*cache_*.db"))
                    {
                        try { m.ThumbBytes += new FileInfo(f).Length; } catch { }
                    }
                }
            }
            catch { }

            return m;
        }

        private static void CleanDirectorySafe(string dirPath, ref double freed, ref int removed)
        {
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath)) return;
            try
            {
                foreach (string file in Directory.GetFiles(dirPath))
                {
                    try
                    {
                        long len = new FileInfo(file).Length;
                        File.Delete(file);
                        freed += len;
                        removed++;
                    }
                    catch { }
                }
                foreach (string sub in Directory.GetDirectories(dirPath))
                {
                    try
                    {
                        long len = GetDirSize(sub);
                        Directory.Delete(sub, true);
                        freed += len;
                        removed++;
                    }
                    catch
                    {
                        CleanDirectorySafe(sub, ref freed, ref removed);
                    }
                }
            }
            catch { }
        }

        public static string CleanSelectedCategories(bool cleanTemp, bool cleanRecycle, bool cleanShaders, bool cleanThumbs)
        {
            if (!cleanTemp && !cleanRecycle && !cleanShaders && !cleanThumbs)
                return "Selecione pelo menos uma categoria para limpar.";

            double freed = 0;
            int removed = 0;
            var cleanedTags = new List<string>();

            if (cleanTemp)
            {
                int r0 = removed;
                CleanDirectorySafe(Path.GetTempPath(), ref freed, ref removed);
                if (removed > r0) cleanedTags.Add("Temp");
            }

            if (cleanRecycle)
            {
                long rbItems;
                long rbBytes = NativeWin32.GetRecycleBinSizeBytes(out rbItems);
                if (rbBytes > 0 || rbItems > 0)
                {
                    if (NativeWin32.EmptyRecycleBin())
                    {
                        freed += rbBytes;
                        removed += (int)Math.Max(1, rbItems);
                        cleanedTags.Add("Lixeira");
                    }
                }
            }

            if (cleanShaders)
            {
                int r0 = removed;
                foreach (string dir in GetShaderCacheDirs())
                    CleanDirectorySafe(dir, ref freed, ref removed);
                if (removed > r0) cleanedTags.Add("Shaders DX");
            }

            if (cleanThumbs)
            {
                int r0 = removed;
                string expDir = GetExplorerCacheDir();
                if (Directory.Exists(expDir))
                {
                    foreach (string f in Directory.GetFiles(expDir, "*cache_*.db"))
                    {
                        try
                        {
                            long len = new FileInfo(f).Length;
                            File.Delete(f);
                            freed += len;
                            removed++;
                        }
                        catch { }
                    }
                }
                if (removed > r0) cleanedTags.Add("Miniaturas");
            }

            string cats = cleanedTags.Count > 0 ? (" [" + string.Join(", ", cleanedTags.ToArray()) + "]") : "";
            return string.Format("✓ Limpeza concluída{0}: {1} itens removidos ({2} liberados).", cats, removed, FormatBytes(freed));
        }

        public static string CleanTempFiles()
        {
            return CleanSelectedCategories(true, false, false, false);
        }

        private static long GetDirSize(string path)
        {
            long sum = 0;
            try
            {
                foreach (string f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                {
                    try { sum += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return sum;
        }
    }
}
