using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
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

    public class NetworkItemModel
    {
        public string ProcessName { get; set; }
        public int PID { get; set; }
        public string RemoteAddress { get; set; }
        public int RemotePort { get; set; }
        public string Path { get; set; }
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
        public bool RequireStart = true;
        public bool AnimateBg = true;
        public int EndActionIndex = 0;
        public int IdleMinIndex = 1;
        public int ThresholdIndex = 1;
        public string OriginalPlanGuid = "";
        public string LastSessionText = "";
    }

    public static class SystemServices
    {
        public const string GUID_BALANCED   = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string GUID_HIGH_PERF  = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string GUID_POWER_SAVER = "a1841308-3541-4fab-bc81-f71556f20b4a";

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
                    else if (k == "RequireStart" && bool.TryParse(v, out bv)) cfg.RequireStart = bv;
                    else if (k == "AnimateBg" && bool.TryParse(v, out bv)) cfg.AnimateBg = bv;
                    else if (k == "EndActionIndex" && int.TryParse(v, out iv)) cfg.EndActionIndex = iv;
                    else if (k == "IdleMinIndex" && int.TryParse(v, out iv)) cfg.IdleMinIndex = iv;
                    else if (k == "ThresholdIndex" && int.TryParse(v, out iv)) cfg.ThresholdIndex = iv;
                    else if (k == "OriginalPlanGuid") cfg.OriginalPlanGuid = v;
                    else if (k == "LastSessionText") cfg.LastSessionText = v;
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
                sb.AppendLine("RequireStart=" + cfg.RequireStart);
                sb.AppendLine("AnimateBg=" + cfg.AnimateBg);
                sb.AppendLine("EndActionIndex=" + cfg.EndActionIndex);
                sb.AppendLine("IdleMinIndex=" + cfg.IdleMinIndex);
                sb.AppendLine("ThresholdIndex=" + cfg.ThresholdIndex);
                sb.AppendLine("OriginalPlanGuid=" + (cfg.OriginalPlanGuid ?? ""));
                sb.AppendLine("LastSessionText=" + (cfg.LastSessionText ?? ""));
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
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PROCTHROTTLEMAX " + cpuCap);
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PROCESSOR PERFBOOSTMODE 0");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_SLEEP STANDBYIDLE 0");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_SLEEP HIBERNATEIDLE 0");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_VIDEO VIDEOIDLE 60");
                    RunHidden("powercfg.exe", "/setacvalueindex " + guid + " SUB_PCIEXPRESS ASPM 2");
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
            if (GetActivePowerPlanGuid() == downloadGuid.ToLowerInvariant())
                SetPowerPlan(downloadGuid);
        }

        public static string GetPlanDisplayName(string guid, string downloadGuid, int cpuCap)
        {
            string g = (guid ?? "").ToLowerInvariant();
            if (g == (downloadGuid ?? "").ToLowerInvariant() || g == GUID_POWER_SAVER)
                return string.Format("Econômico ({0}%)", cpuCap);
            if (g == GUID_BALANCED) return "Equilibrado";
            if (g == GUID_HIGH_PERF) return "Alto Desempenho";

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
                list.Add(new NetworkItemModel
                {
                    ProcessName = pm != null ? pm.Name : ("Sistema (" + c.Pid + ")"),
                    PID = c.Pid,
                    RemoteAddress = c.RemoteIp,
                    RemotePort = c.RemotePort,
                    Path = pm != null ? pm.Path : ""
                });
            }
            list.Sort((a, b) => string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase));
            return list;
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

        public static string CleanTempFiles()
        {
            double freed = 0;
            int removed = 0;
            string tempDir = Path.GetTempPath();
            if (Directory.Exists(tempDir))
            {
                foreach (string file in Directory.GetFiles(tempDir))
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        long len = fi.Length;
                        File.Delete(file);
                        freed += len;
                        removed++;
                    }
                    catch { }
                }
                foreach (string dir in Directory.GetDirectories(tempDir))
                {
                    try
                    {
                        long len = GetDirSize(dir);
                        Directory.Delete(dir, true);
                        freed += len;
                        removed++;
                    }
                    catch { }
                }
            }
            return string.Format("✓ {0} itens temporários removidos ({1} liberados).", removed, FormatBytes(freed));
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
