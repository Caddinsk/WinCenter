using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace WinCenter
{
    public class MainController
    {
        private readonly Window _win;
        private readonly AppConfig _cfg;
        private readonly DispatcherTimer _timer;
        private WinForms.NotifyIcon _trayIcon;
        private WinForms.ToolStripMenuItem _trayPerfItem;
        private WinForms.ToolStripMenuItem _trayToggleItem;

        // Animated background state
        private Canvas _animCanvas;
        private readonly List<FrameworkElement> _animDots = new List<FrameworkElement>();
        private bool _animRunning;

        // Power & telemetry state
        private string _originalPlanGuid;
        private string _downloadPlanGuid;
        private string _maxPerfPlanGuid;
        private bool _perfModeActive;
        private DateTime _perfStartTime;
        private readonly Dictionary<int, ProcessPriorityClass> _boostedPids = new Dictionary<int, ProcessPriorityClass>();
        private int _currentBoostedPid;
        private string _currentBoostedName = "";
        private readonly Queue<double> _cpuHistory = new Queue<double>();
        private static readonly HashSet<string> BoostExcludedProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "smss", "csrss", "wininit", "services", "lsass", "svchost",
            "dwm", "explorer", "SearchHost", "SearchApp", "StartMenuExperienceHost", "ShellExperienceHost",
            "TextInputHost", "ApplicationFrameHost", "Taskmgr", "WinCenter", "audiodg", "conhost"
        };

        private bool _downloadModeActive;
        private DateTime _modeStartTime;
        private long _lastRxBytes;
        private DateTime _lastSampleTime;
        private double _sessionBytes;
        private double _peakMBps;
        private bool _sawActiveDownload;
        private DateTime? _lowSpeedStart;
        private int _monitorCountdown;
        private string _pendingAction;
        private int _graceSecondsLeft;
        private DateTime? _fixedTimerDeadline;
        private bool _mutedByPanel;
        private int _tickCount;
        private double _usedRamGB;
        private double _totalRamGB;
        private PerformanceCounter _cpuCounter;
        private PerformanceCounter _diskCounter;
        private readonly Queue<double> _speedHistory = new Queue<double>();

        // Lists
        private List<StartupItemModel> _startupAll = new List<StartupItemModel>();
        private bool _startupOnlyActive;
        private List<ProcessItemModel> _procAll = new List<ProcessItemModel>();
        private string _procSort = "RAM";
        private List<NetworkItemModel> _netAll = new List<NetworkItemModel>();
        private int _netLoadGen;

        // Ping / Jitter, Heavy Apps & Safe Cleanup state
        private readonly Queue<int> _pingHistory = new Queue<int>();
        private volatile bool _pingInFlight;
        private volatile bool _closingHeavy;
        private CleanupPreviewModel _cleanPreview;
        private volatile bool _cleanScanInFlight;

        // Brushes
        private static readonly SolidColorBrush BWhite     = new SolidColorBrush(Color.FromRgb(255, 255, 255));
        private static readonly SolidColorBrush BBlack     = new SolidColorBrush(Color.FromRgb(7, 7, 9));
        private static readonly SolidColorBrush BMuted     = new SolidColorBrush(Color.FromRgb(132, 132, 144));
        private static readonly SolidColorBrush BDim       = new SolidColorBrush(Color.FromRgb(108, 108, 120));
        private static readonly SolidColorBrush BCyan      = new SolidColorBrush(Color.FromRgb(0, 212, 255));
        private static readonly SolidColorBrush BEmerald   = new SolidColorBrush(Color.FromRgb(52, 211, 153));
        private static readonly SolidColorBrush BAmber     = new SolidColorBrush(Color.FromRgb(251, 191, 36));
        private static readonly SolidColorBrush BCoral     = new SolidColorBrush(Color.FromRgb(251, 113, 133));
        private static readonly SolidColorBrush BNavBgOn   = new SolidColorBrush(Color.FromRgb(20, 20, 26));
        private static readonly SolidColorBrush BNavBdOn   = new SolidColorBrush(Color.FromRgb(38, 38, 48));
        private static readonly SolidColorBrush BRowBtnOff = new SolidColorBrush(Color.FromRgb(20, 20, 25));
        private static readonly SolidColorBrush BRowBtnOn  = new SolidColorBrush(Color.FromRgb(38, 38, 48));

        public Window Window { get { return _win; } }

        public MainController()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinCenter.MainWindow.xaml"))
            {
                _win = (Window)XamlReader.Load(stream);
            }

            _cfg = SystemServices.LoadConfig();
            // Crash-safe recovery: if previous session ended unexpectedly with DND enabled, restore notifications
            if (_cfg.DndActiveByApp) SystemServices.RestoreDoNotDisturb(_cfg);
            for (int i = 0; i < 60; i++)
            {
                _speedHistory.Enqueue(0.0);
                _cpuHistory.Enqueue(0.0);
            }

            // Init performance counters safely
            try { _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total"); _cpuCounter.NextValue(); } catch { }
            try { _diskCounter = new PerformanceCounter("PhysicalDisk", "Disk Bytes/sec", "_Total"); _diskCounter.NextValue(); } catch { }
            NativeWin32.GetMemoryGB(out _usedRamGB, out _totalRamGB);

            // Portable power plan detection
            _downloadPlanGuid = SystemServices.EnsureDownloadPowerPlan(GetCpuCapFromIndex(_cfg.CpuCapIndex));
            _maxPerfPlanGuid  = SystemServices.EnsureMaxPerfPowerPlan(_cfg.PerfProfileIndex);
            string currentPlan = SystemServices.GetActivePowerPlanGuid();
            if (!string.IsNullOrEmpty(_cfg.OriginalPlanGuid) &&
                _cfg.OriginalPlanGuid != _downloadPlanGuid &&
                _cfg.OriginalPlanGuid != _maxPerfPlanGuid &&
                _cfg.OriginalPlanGuid != SystemServices.GUID_POWER_SAVER)
            {
                _originalPlanGuid = _cfg.OriginalPlanGuid;
            }
            else if (currentPlan != _downloadPlanGuid &&
                     currentPlan != _maxPerfPlanGuid &&
                     currentPlan != SystemServices.GUID_POWER_SAVER)
            {
                _originalPlanGuid = currentPlan;
                _cfg.OriginalPlanGuid = currentPlan;
                SystemServices.SaveConfig(_cfg);
            }
            else
            {
                _originalPlanGuid = SystemServices.GUID_BALANCED;
            }

            _lastRxBytes = SystemServices.GetTotalRxBytes();
            _lastSampleTime = DateTime.Now;

            SetupEmbeddedIconsAndTray();
            ApplyLoadedConfigToUI();
            WireEvents();
            BuildAnimatedDots();
            if (_cfg.AnimateBg) StartBackgroundAnimation();

            UpdatePlanUI();
            UpdateMuteUI();
            UpdateGameModeUI();
            UpdateHeavyAppsBadge();
            double initFreeRam = Math.Max(0, _totalRamGB - _usedRamGB);
            F<TextBlock>("HdrTelemetry").Text = string.Format("CPU 0%  ·  RAM {0:N1} / {1:N1} GB  ·  ↓ 0,0 MB/s", _usedRamGB, _totalRamGB);
            F<TextBlock>("TxtPerfRam").Text = string.Format("{0:N1} / {1:N0} GB", _usedRamGB, _totalRamGB);
            F<TextBlock>("TxtPerfRamSub").Text = string.Format("Livre: {0:N1} GB", initFreeRam);
            ShowTab("Performance");
            TriggerPingSampleAsync();

            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private T F<T>(string name) where T : class { return _win.FindName(name) as T; }

        private void SetupEmbeddedIconsAndTray()
        {
            try
            {
                // Load crisp 512x512 PNG for Window.Icon, Titlebar, and Hero Emblem (zero 16px stretch!)
                using (var pngStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinCenter.logo.png"))
                {
                    if (pngStream != null)
                    {
                        byte[] pngBytes = new byte[pngStream.Length];
                        pngStream.Read(pngBytes, 0, pngBytes.Length);
                        using (var msPng = new MemoryStream(pngBytes))
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.StreamSource = msPng;
                            bmp.EndInit();
                            bmp.Freeze();
                            _win.Icon = bmp;
                            var titleImg = F<Image>("TitleLogoImg");
                            var heroImg  = F<Image>("HeroLogoImg");
                            if (titleImg != null) titleImg.Source = bmp;
                            if (heroImg != null)  heroImg.Source = bmp;
                        }
                    }
                }

                // Load multi-res ICO for crisp Windows System Tray NotifyIcon
                using (var icoStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WinCenter.icon.ico"))
                {
                    if (icoStream != null)
                    {
                        byte[] bytes = new byte[icoStream.Length];
                        icoStream.Read(bytes, 0, bytes.Length);
                        using (var ms2 = new MemoryStream(bytes))
                        {
                            _trayIcon = new WinForms.NotifyIcon();
                            _trayIcon.Icon = new System.Drawing.Icon(ms2, 32, 32);
                            _trayIcon.Text = "WinCenter — Modo Normal";
                            _trayIcon.Visible = true;
                            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };

                            var menu = new WinForms.ContextMenuStrip();
                            var openItem = new WinForms.ToolStripMenuItem("Abrir WinCenter");
                            openItem.Click += delegate { RestoreFromTray(); };

                            _trayPerfItem = new WinForms.ToolStripMenuItem("Ativar Modo Desempenho");
                            _trayPerfItem.Click += delegate
                            {
                                _win.Dispatcher.Invoke(new Action(delegate
                                {
                                    if (_perfModeActive) DisablePerformanceMode("Encerrado pela bandeja", true);
                                    else EnablePerformanceMode();
                                }));
                            };

                            _trayToggleItem = new WinForms.ToolStripMenuItem("Ativar Modo Download");
                            _trayToggleItem.Click += delegate
                            {
                                _win.Dispatcher.Invoke(new Action(delegate
                                {
                                    if (_downloadModeActive) DisableDownloadMode("Encerrado pela bandeja", true);
                                    else EnableDownloadMode();
                                }));
                            };

                            var monItem = new WinForms.ToolStripMenuItem("Apagar Monitores (3s)");
                            monItem.Click += delegate
                            {
                                _win.Dispatcher.Invoke(new Action(StartMonitorOffCountdown));
                            };

                            var exitItem = new WinForms.ToolStripMenuItem("Sair (restaura plano)");
                            exitItem.Click += delegate
                            {
                                _win.Dispatcher.Invoke(new Action(delegate
                                {
                                    if (_perfModeActive) DisablePerformanceMode("Fechado pela bandeja", true);
                                    if (_downloadModeActive) DisableDownloadMode("Fechado pela bandeja", true);
                                    _win.Close();
                                }));
                            };

                            menu.Items.Add(openItem);
                            menu.Items.Add(new WinForms.ToolStripSeparator());
                            menu.Items.Add(_trayPerfItem);
                            menu.Items.Add(_trayToggleItem);
                            menu.Items.Add(monItem);
                            menu.Items.Add(new WinForms.ToolStripSeparator());
                            menu.Items.Add(exitItem);
                            _trayIcon.ContextMenuStrip = menu;
                        }
                    }
                }
            }
            catch { }
        }

        private void MinimizeToTray()
        {
            StopBackgroundAnimation();
            _win.Hide();
        }

        private void RestoreFromTray()
        {
            _win.Show();
            _win.WindowState = WindowState.Normal;
            _win.Activate();
            if (_cfg.AnimateBg) StartBackgroundAnimation();
        }

        // =====================================================================
        // GPU-ACCELERATED ANIMATED TWINKLING PIXELS BACKGROUND
        // =====================================================================
        private void BuildAnimatedDots()
        {
            _animCanvas = F<Canvas>("AnimDotCanvas");
            if (_animCanvas == null) return;
            _animCanvas.Children.Clear();
            _animDots.Clear();

            var rnd = new Random(4207);
            // 54 grid-snapped twinkling micro-pixels across the 924x600 workspace
            for (int i = 0; i < 58; i++)
            {
                double x = rnd.Next(1, 21) * 44 + 10;
                double y = rnd.Next(0, 15) * 44 + 10;
                if (rnd.Next(2) == 0) { x += 22; y += 18; }

                bool isCyan = (i % 5 == 0);
                double sz = (i % 4 == 0) ? 2.6 : 2.0;

                var rect = new Rectangle();
                rect.Width = sz;
                rect.Height = sz;
                rect.RadiusX = 0.5;
                rect.RadiusY = 0.5;
                rect.Fill = isCyan ? BCyan : BWhite;
                rect.Opacity = 0.04;
                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);

                // Store animation params in Tag
                double minOp = 0.03;
                double maxOp = isCyan ? (0.45 + rnd.NextDouble() * 0.35) : (0.28 + rnd.NextDouble() * 0.45);
                double durSec = 1.6 + rnd.NextDouble() * 3.4;
                double delaySec = rnd.NextDouble() * 4.5;
                rect.Tag = new double[] { minOp, maxOp, durSec, delaySec };

                _animCanvas.Children.Add(rect);
                _animDots.Add(rect);
            }
        }

        private void StartBackgroundAnimation()
        {
            if (_animRunning || _animCanvas == null) return;
            _animCanvas.Visibility = Visibility.Visible;
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };

            foreach (var el in _animDots)
            {
                var p = el.Tag as double[];
                if (p == null) continue;
                var anim = new DoubleAnimation
                {
                    From = p[0],
                    To = p[1],
                    Duration = TimeSpan.FromSeconds(p[2]),
                    BeginTime = TimeSpan.FromSeconds(p[3]),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = ease
                };
                el.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            _animRunning = true;
        }

        private void StopBackgroundAnimation()
        {
            if (!_animRunning) return;
            foreach (var el in _animDots)
            {
                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 0.04;
            }
            _animRunning = false;
        }

        // =====================================================================
        // CONFIG & UI HELPERS
        // =====================================================================
        private int GetCpuCapFromIndex(int idx)
        {
            int[] caps = new[] { 30, 45, 60, 80 };
            if (idx >= 0 && idx < caps.Length) return caps[idx];
            return 45;
        }

        private int GetSelectedCpuCap()
        {
            var cmb = F<ComboBox>("CmbCpuCap");
            return cmb != null ? GetCpuCapFromIndex(cmb.SelectedIndex) : 45;
        }

        private void ApplyLoadedConfigToUI()
        {
            F<CheckBox>("ChkPreventHibernate").IsChecked     = _cfg.PreventHibernate;
            F<CheckBox>("ChkAutoMonitorOff").IsChecked       = _cfg.AutoMonitorOff;
            F<CheckBox>("ChkAutoIdle").IsChecked             = _cfg.AutoIdle;
            F<CheckBox>("ChkWaitDisk").IsChecked             = _cfg.WaitDisk;
            F<CheckBox>("ChkAutoMute").IsChecked             = _cfg.AutoMute;
            F<CheckBox>("ChkRequireStart").IsChecked         = _cfg.RequireStart;
            F<CheckBox>("ChkAnimateBg").IsChecked            = _cfg.AnimateBg;

            F<CheckBox>("ChkPerfKeepAwake").IsChecked        = _cfg.PerfKeepAwake;
            F<CheckBox>("ChkPerfKeepDisplay").IsChecked      = _cfg.PerfKeepDisplay;
            F<CheckBox>("ChkPerfTrimRam").IsChecked          = _cfg.PerfTrimRam;
            F<CheckBox>("ChkPerfBoostForeground").IsChecked  = _cfg.PerfBoostForeground;
            F<CheckBox>("ChkPerfLowLatency").IsChecked       = _cfg.PerfLowLatency;
            F<CheckBox>("ChkPerfDnd").IsChecked              = _cfg.PerfDnd;

            F<CheckBox>("ChkCleanTemp").IsChecked            = _cfg.CleanTemp;
            F<CheckBox>("ChkCleanRecycle").IsChecked         = _cfg.CleanRecycle;
            F<CheckBox>("ChkCleanShaders").IsChecked         = _cfg.CleanShaders;
            F<CheckBox>("ChkCleanThumbs").IsChecked          = _cfg.CleanThumbs;

            var cmbEnd = F<ComboBox>("CmbEndAction");
            if (_cfg.EndActionIndex >= 0 && _cfg.EndActionIndex < cmbEnd.Items.Count) cmbEnd.SelectedIndex = _cfg.EndActionIndex;
            var cmbIdle = F<ComboBox>("CmbIdleMinutes");
            if (_cfg.IdleMinIndex >= 0 && _cfg.IdleMinIndex < cmbIdle.Items.Count) cmbIdle.SelectedIndex = _cfg.IdleMinIndex;
            var cmbTh = F<ComboBox>("CmbThreshold");
            if (_cfg.ThresholdIndex >= 0 && _cfg.ThresholdIndex < cmbTh.Items.Count) cmbTh.SelectedIndex = _cfg.ThresholdIndex;
            var cmbCpu = F<ComboBox>("CmbCpuCap");
            if (_cfg.CpuCapIndex >= 0 && _cfg.CpuCapIndex < cmbCpu.Items.Count) cmbCpu.SelectedIndex = _cfg.CpuCapIndex;

            var cmbPerfProf = F<ComboBox>("CmbPerfProfile");
            if (_cfg.PerfProfileIndex >= 0 && _cfg.PerfProfileIndex < cmbPerfProf.Items.Count) cmbPerfProf.SelectedIndex = _cfg.PerfProfileIndex;
            var cmbPerfPrio = F<ComboBox>("CmbPerfPriority");
            if (_cfg.PerfPriorityIndex >= 0 && _cfg.PerfPriorityIndex < cmbPerfPrio.Items.Count) cmbPerfPrio.SelectedIndex = _cfg.PerfPriorityIndex;
            var cmbPing = F<ComboBox>("CmbPingHost");
            if (_cfg.PingHostIndex >= 0 && _cfg.PingHostIndex < cmbPing.Items.Count) cmbPing.SelectedIndex = _cfg.PingHostIndex;

            if (!string.IsNullOrEmpty(_cfg.LastSessionText))
                F<TextBlock>("TxtAutoStatus").Text = _cfg.LastSessionText;
            if (!string.IsNullOrEmpty(_cfg.LastPerfSessionText))
                F<TextBlock>("TxtPerfStatus").Text = _cfg.LastPerfSessionText;
        }

        private void SaveCurrentConfig()
        {
            _cfg.PreventHibernate    = F<CheckBox>("ChkPreventHibernate").IsChecked == true;
            _cfg.AutoMonitorOff      = F<CheckBox>("ChkAutoMonitorOff").IsChecked == true;
            _cfg.AutoIdle            = F<CheckBox>("ChkAutoIdle").IsChecked == true;
            _cfg.WaitDisk            = F<CheckBox>("ChkWaitDisk").IsChecked == true;
            _cfg.AutoMute            = F<CheckBox>("ChkAutoMute").IsChecked == true;
            _cfg.RequireStart        = F<CheckBox>("ChkRequireStart").IsChecked == true;
            _cfg.AnimateBg           = F<CheckBox>("ChkAnimateBg").IsChecked == true;
            _cfg.EndActionIndex      = F<ComboBox>("CmbEndAction").SelectedIndex;
            _cfg.IdleMinIndex        = F<ComboBox>("CmbIdleMinutes").SelectedIndex;
            _cfg.ThresholdIndex      = F<ComboBox>("CmbThreshold").SelectedIndex;
            _cfg.CpuCapIndex         = F<ComboBox>("CmbCpuCap").SelectedIndex;
            _cfg.PerfKeepAwake       = F<CheckBox>("ChkPerfKeepAwake").IsChecked == true;
            _cfg.PerfKeepDisplay     = F<CheckBox>("ChkPerfKeepDisplay").IsChecked == true;
            _cfg.PerfTrimRam         = F<CheckBox>("ChkPerfTrimRam").IsChecked == true;
            _cfg.PerfBoostForeground = F<CheckBox>("ChkPerfBoostForeground").IsChecked == true;
            _cfg.PerfLowLatency      = F<CheckBox>("ChkPerfLowLatency").IsChecked == true;
            _cfg.PerfDnd             = F<CheckBox>("ChkPerfDnd").IsChecked == true;
            _cfg.PerfProfileIndex    = F<ComboBox>("CmbPerfProfile").SelectedIndex;
            _cfg.PerfPriorityIndex   = F<ComboBox>("CmbPerfPriority").SelectedIndex;
            _cfg.PingHostIndex       = F<ComboBox>("CmbPingHost").SelectedIndex;
            _cfg.CleanTemp           = F<CheckBox>("ChkCleanTemp").IsChecked == true;
            _cfg.CleanRecycle        = F<CheckBox>("ChkCleanRecycle").IsChecked == true;
            _cfg.CleanShaders        = F<CheckBox>("ChkCleanShaders").IsChecked == true;
            _cfg.CleanThumbs         = F<CheckBox>("ChkCleanThumbs").IsChecked == true;
            SystemServices.SaveConfig(_cfg);
        }

        private void UpdatePlanUI()
        {
            string cur = SystemServices.GetActivePowerPlanGuid();
            string name = SystemServices.GetPlanDisplayName(cur, _downloadPlanGuid, GetSelectedCpuCap(), _maxPerfPlanGuid);
            F<Button>("BtnCyclePlan").Content = "Plano: " + name;
            var perfPlanBtn = F<Button>("BtnPerfCyclePlan");
            if (perfPlanBtn != null) perfPlanBtn.Content = "Plano: " + name;
            if (!_downloadModeActive && !_perfModeActive)
                F<TextBlock>("SideSubInfo").Text = name + " · 00:00:00";
        }

        private void CyclePowerPlan()
        {
            string cur = SystemServices.GetActivePowerPlanGuid();
            if (cur == _originalPlanGuid)
            {
                SystemServices.ConfigureMaxPerfPowerPlan(_maxPerfPlanGuid, F<ComboBox>("CmbPerfProfile").SelectedIndex, F<CheckBox>("ChkPerfKeepAwake").IsChecked == true);
                SystemServices.SetPowerPlan(_maxPerfPlanGuid);
            }
            else if (cur == _maxPerfPlanGuid)
            {
                if (_perfModeActive) DisablePerformanceMode("Alternado p/ Econômico", false);
                SystemServices.SetDownloadCpuCap(_downloadPlanGuid, GetSelectedCpuCap());
                SystemServices.SetPowerPlan(_downloadPlanGuid);
            }
            else
            {
                if (_downloadModeActive) DisableDownloadMode("Alternado p/ Normal", true);
                else if (_perfModeActive) DisablePerformanceMode("Alternado p/ Normal", true);
                else SystemServices.SetPowerPlan(_originalPlanGuid);
            }
            UpdatePlanUI();
        }

        private void UpdateMuteUI()
        {
            F<Button>("BtnMuteQuick").Content = NativeWin32.GetMute() ? "Som: Mudo" : "Som: On";
        }

        private void UpdateGameModeUI()
        {
            var btn = F<Button>("BtnPerfGameMode");
            if (btn != null)
                btn.Content = SystemServices.GetGameModeEnabled() ? "Jogo: On" : "Jogo: Off";
        }

        private void UpdateHeavyAppsBadge()
        {
            var btn = F<Button>("BtnPerfCloseHeavy");
            if (btn == null || _closingHeavy) return;
            var apps = SystemServices.ParseHeavyAppsList(_cfg.HeavyAppsList);
            int running = SystemServices.CountRunningHeavyApps(apps);
            btn.Content = running > 0 ? string.Format("Fechar pesados ({0})", running) : "Fechar pesados";
        }

        private string GetSelectedPingHost()
        {
            var cmb = F<ComboBox>("CmbPingHost");
            int idx = cmb != null ? cmb.SelectedIndex : 0;
            if (idx == 1) return "8.8.8.8";
            if (idx == 2) return null;
            return "1.1.1.1";
        }

        private void ResetPingUI()
        {
            _pingHistory.Clear();
            string host = GetSelectedPingHost();
            var tPing = F<TextBlock>("TxtPerfPing");
            var tJit  = F<TextBlock>("TxtPerfJitter");
            if (tPing == null || tJit == null) return;
            if (host == null)
            {
                tPing.Text = "Off";
                tPing.Foreground = BMuted;
                tJit.Text = "Monitor pausado";
            }
            else
            {
                tPing.Text = "— ms";
                tPing.Foreground = BEmerald;
                tJit.Text = host + " · medindo";
            }
        }

        private void TriggerPingSampleAsync()
        {
            if (_pingInFlight) return;
            string host = GetSelectedPingHost();
            if (string.IsNullOrEmpty(host)) return;

            _pingInFlight = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                int rtt = -1;
                try
                {
                    using (var ping = new Ping())
                    {
                        var reply = ping.Send(host, 900);
                        if (reply != null && reply.Status == IPStatus.Success)
                            rtt = (int)reply.RoundtripTime;
                    }
                }
                catch { rtt = -1; }
                finally { _pingInFlight = false; }

                try
                {
                    _win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (GetSelectedPingHost() != host) return;
                        _pingHistory.Enqueue(rtt);
                        while (_pingHistory.Count > 10) _pingHistory.Dequeue();

                        int[] arr = _pingHistory.ToArray();
                        int loss = 0;
                        int jitterSum = 0;
                        int jitterPairs = 0;
                        int prevOk = -1;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            if (arr[i] < 0) { loss++; continue; }
                            if (prevOk >= 0) { jitterSum += Math.Abs(arr[i] - prevOk); jitterPairs++; }
                            prevOk = arr[i];
                        }
                        int jitter = jitterPairs > 0 ? (int)Math.Round(jitterSum / (double)jitterPairs) : 0;
                        int lossPct = arr.Length > 0 ? (int)Math.Round((loss * 100.0) / arr.Length) : 0;

                        var tPing = F<TextBlock>("TxtPerfPing");
                        var tJit  = F<TextBlock>("TxtPerfJitter");
                        if (tPing == null || tJit == null) return;

                        if (rtt < 0)
                        {
                            tPing.Text = "Perda";
                            tPing.Foreground = BCoral;
                        }
                        else
                        {
                            tPing.Text = rtt + " ms";
                            tPing.Foreground = rtt <= 35 ? BEmerald : (rtt <= 80 ? BAmber : BCoral);
                        }

                        if (lossPct > 0)
                            tJit.Text = string.Format("Jitter {0} ms · {1}% perda", jitter, lossPct);
                        else
                            tJit.Text = string.Format("Jitter {0} ms · {1}", jitter, host);
                    }));
                }
                catch { }
            });
        }

        private void ShowTab(string tab)
        {
            var map = new Dictionary<string, object[]>
            {
                { "Performance", new object[] { F<Grid>("PagePerformance"), F<Button>("NavPerformance"), F<Ellipse>("DotPerformance") } },
                { "Download",    new object[] { F<Grid>("PageDownload"),    F<Button>("NavDownload"),    F<Ellipse>("DotDownload") } },
                { "Startup",     new object[] { F<Grid>("PageStartup"),     F<Button>("NavStartup"),     F<Ellipse>("DotStartup") } },
                { "Processes",   new object[] { F<Grid>("PageProcesses"),   F<Button>("NavProcesses"),   F<Ellipse>("DotProcesses") } },
                { "Network",     new object[] { F<Grid>("PageNetwork"),     F<Button>("NavNetwork"),     F<Ellipse>("DotNetwork") } },
                { "System",      new object[] { F<Grid>("PageSystem"),      F<Button>("NavSystem"),      F<Ellipse>("DotSystem") } }
            };

            foreach (var kv in map)
            {
                bool on = (kv.Key == tab);
                ((Grid)kv.Value[0]).Visibility    = on ? Visibility.Visible : Visibility.Collapsed;
                ((Ellipse)kv.Value[2]).Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                var btn = (Button)kv.Value[1];
                btn.Background  = on ? BNavBgOn : Brushes.Transparent;
                btn.BorderBrush = on ? BNavBdOn : Brushes.Transparent;
                btn.Foreground  = on ? BWhite   : BMuted;
            }

            if (tab == "Performance") { UpdateHeavyAppsBadge(); TriggerPingSampleAsync(); }
            if (tab == "Startup"   && _startupAll.Count == 0) LoadStartup();
            if (tab == "Processes" && _procAll.Count == 0)    LoadProcesses();
            if (tab == "Network"   && _netAll.Count == 0)     LoadNetwork();
            if (tab == "System")
            {
                if (F<UniformGrid>("DiskCardsPanel").Children.Count == 0) LoadDisks();
                if (_cleanPreview == null) ScanCleanupAsync();
            }
        }

        // =====================================================================
        // MAX PERFORMANCE MODE ACTIONS
        // =====================================================================
        private ProcessPriorityClass GetSelectedBoostPriority()
        {
            var cmb = F<ComboBox>("CmbPerfPriority");
            return (cmb != null && cmb.SelectedIndex == 1) ? ProcessPriorityClass.High : ProcessPriorityClass.AboveNormal;
        }

        private string GetPerfProfileLabel(int idx)
        {
            if (idx == 1) return "Estável 99%";
            if (idx == 2) return "Ultra 100%";
            return "Turbo 100%";
        }

        private void EnablePerformanceMode()
        {
            SaveCurrentConfig();
            if (_downloadModeActive)
                DisableDownloadMode("Trocado p/ Desempenho", false);

            int profIdx = F<ComboBox>("CmbPerfProfile").SelectedIndex;
            bool keepAwake = F<CheckBox>("ChkPerfKeepAwake").IsChecked == true;
            bool keepDisplay = F<CheckBox>("ChkPerfKeepDisplay").IsChecked == true;
            bool lowLat = F<CheckBox>("ChkPerfLowLatency").IsChecked == true;
            bool trimRam = F<CheckBox>("ChkPerfTrimRam").IsChecked == true;
            bool dndOn = F<CheckBox>("ChkPerfDnd").IsChecked == true;

            _perfModeActive = true;
            _perfStartTime = DateTime.Now;
            _currentBoostedPid = 0;
            _currentBoostedName = "";

            SystemServices.ConfigureMaxPerfPowerPlan(_maxPerfPlanGuid, profIdx, keepAwake);
            SystemServices.SetPowerPlan(_maxPerfPlanGuid);

            if (keepAwake)
                NativeWin32.AcquireKeepAwake("WinCenter: Modo Desempenho Maximo", keepDisplay);
            else
                NativeWin32.ReleaseKeepAwake();

            NativeWin32.SetHighResolutionTimer(lowLat);

            if (dndOn)
                SystemServices.EnableDoNotDisturb(_cfg);
            else
                SystemServices.RestoreDoNotDisturb(_cfg);

            string trimInfo = "";
            if (trimRam)
            {
                int count;
                double freedMB = NativeWin32.TrimWorkingSets(out count);
                NativeWin32.GetMemoryGB(out _usedRamGB, out _totalRamGB);
                if (freedMB > 0)
                    trimInfo = string.Format(" · {0:N0} MB RAM liberados", freedMB);
            }

            F<Ellipse>("SideDot").Fill = BEmerald;
            F<TextBlock>("SideModeLabel").Text = "Desempenho Máx";
            F<TextBlock>("SideModeLabel").Foreground = BWhite;

            var btn = F<Button>("BtnTogglePerf");
            btn.Content = "Encerrar desempenho →";
            btn.Background = BEmerald;
            btn.Foreground = BBlack;

            if (_trayIcon != null) _trayIcon.Text = "WinCenter — Modo Desempenho Máximo";
            if (_trayPerfItem != null) _trayPerfItem.Text = "Encerrar Modo Desempenho";

            F<TextBlock>("TxtPerfCpuSub").Text = GetPerfProfileLabel(profIdx);
            F<TextBlock>("TxtPerfTimerSub").Text = NativeWin32.IsHighResTimerActive ? "Timer: 1,0 ms" : "Timer: padrão";
            F<TextBlock>("TxtPerfFocus").Text = (F<CheckBox>("ChkPerfBoostForeground").IsChecked == true) ? "Monitorando…" : "Auto-Boost off";

            UpdatePlanUI();
            var st = F<TextBlock>("TxtPerfStatus");
            st.Text = string.Format("Desempenho máximo ativo ({0}){1}{2}{3}.",
                GetPerfProfileLabel(profIdx),
                dndOn ? " · Não Perturbe" : "",
                keepAwake ? " · Anti-hibernação" : "",
                trimInfo);
            st.Foreground = BEmerald;
        }

        private void DisablePerformanceMode(string reason, bool restoreOriginalPlan)
        {
            if (_perfModeActive)
            {
                TimeSpan el = DateTime.Now - _perfStartTime;
                if (el.TotalSeconds >= 10)
                {
                    _cfg.LastPerfSessionText = string.Format("Última sessão ({0}): {1:00}:{2:00}:{3:00} · {4}",
                        DateTime.Now.ToString("dd/MM HH:mm"), (int)el.TotalHours, el.Minutes, el.Seconds, reason);
                    SystemServices.SaveConfig(_cfg);
                }
            }

            _perfModeActive = false;
            RestoreAllBoostedPriorities();
            NativeWin32.SetHighResolutionTimer(false);
            SystemServices.RestoreDoNotDisturb(_cfg);
            if (!_downloadModeActive)
                NativeWin32.ReleaseKeepAwake();

            if (restoreOriginalPlan)
                SystemServices.SetPowerPlan(_originalPlanGuid);

            var btn = F<Button>("BtnTogglePerf");
            btn.Content = "Ativar desempenho →";
            btn.Background = BWhite;
            btn.Foreground = BBlack;

            if (_trayPerfItem != null) _trayPerfItem.Text = "Ativar Modo Desempenho";

            if (!_downloadModeActive)
            {
                F<Ellipse>("SideDot").Fill = BDim;
                F<TextBlock>("SideModeLabel").Text = "Modo Normal";
                if (_trayIcon != null) _trayIcon.Text = "WinCenter — Modo Normal";
            }

            F<TextBlock>("TxtPerfCpuSub").Text = "Normal";
            F<TextBlock>("TxtPerfFocus").Text = "Inativo";
            F<TextBlock>("TxtPerfTimerSub").Text = "Timer: padrão";

            UpdatePlanUI();
            var st = F<TextBlock>("TxtPerfStatus");
            st.Text = restoreOriginalPlan ? "Plano original e prioridades restaurados." : "Modo Desempenho pausado.";
            st.Foreground = BMuted;
        }

        private void RestoreSingleBoostedPid(int pid)
        {
            ProcessPriorityClass orig;
            if (!_boostedPids.TryGetValue(pid, out orig)) return;
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    if (!p.HasExited) p.PriorityClass = orig;
                }
            }
            catch { }
            _boostedPids.Remove(pid);
        }

        private void RestoreAllBoostedPriorities()
        {
            var pids = new List<int>(_boostedPids.Keys);
            foreach (int pid in pids) RestoreSingleBoostedPid(pid);
            _boostedPids.Clear();
            _currentBoostedPid = 0;
            _currentBoostedName = "";
        }

        private void UpdateForegroundBoost()
        {
            if (!_perfModeActive) return;
            if (F<CheckBox>("ChkPerfBoostForeground").IsChecked != true)
            {
                if (_boostedPids.Count > 0) RestoreAllBoostedPriorities();
                return;
            }

            int fgPid = NativeWin32.GetForegroundProcessId();
            if (fgPid <= 4) return;
            if (fgPid == _currentBoostedPid) return;

            // Restore previously boosted foreground app when focus leaves it
            if (_currentBoostedPid > 0)
            {
                RestoreSingleBoostedPid(_currentBoostedPid);
                _currentBoostedPid = 0;
                _currentBoostedName = "";
            }

            try
            {
                using (var proc = Process.GetProcessById(fgPid))
                {
                    if (proc.HasExited) return;
                    string name = proc.ProcessName;
                    if (BoostExcludedProcs.Contains(name))
                    {
                        _currentBoostedName = "";
                        return;
                    }

                    ProcessPriorityClass target = GetSelectedBoostPriority();
                    ProcessPriorityClass cur = proc.PriorityClass;
                    if (!_boostedPids.ContainsKey(fgPid))
                        _boostedPids[fgPid] = cur;

                    if (cur != ProcessPriorityClass.RealTime && cur != target)
                        proc.PriorityClass = target;

                    _currentBoostedPid = fgPid;
                    _currentBoostedName = name;
                }
            }
            catch
            {
                _currentBoostedPid = 0;
                _currentBoostedName = "";
            }
        }

        // =====================================================================
        // DOWNLOAD MODE ACTIONS
        // =====================================================================
        private void StartMonitorOffCountdown()
        {
            _monitorCountdown = 3;
            F<Button>("BtnMonitorOff").Content = "Apagando (3s)";
        }

        private void CancelPendingAction()
        {
            _pendingAction = null;
            _graceSecondsLeft = 0;
            _lowSpeedStart = null;
            F<Button>("BtnCancelAction").Visibility = Visibility.Collapsed;
            F<Button>("BtnSnooze").Visibility = Visibility.Collapsed;
        }

        private void UpdateFixedTimer()
        {
            var sel = F<ComboBox>("CmbFixedTimer").SelectedItem as ComboBoxItem;
            int mins = 0;
            if (sel != null && sel.Tag != null) int.TryParse(sel.Tag.ToString(), out mins);
            _fixedTimerDeadline = (mins > 0 && _downloadModeActive) ? (DateTime?)DateTime.Now.AddMinutes(mins) : null;
        }

        private void ApplyDownloadAntiHibernate(bool enable)
        {
            if (enable)
            {
                SystemServices.EnforceNoSleepOnPlan(_downloadPlanGuid);
                SystemServices.SetPowerPlan(_downloadPlanGuid);
                NativeWin32.AcquireKeepAwake("WinCenter: Modo Download Ativo (Anti-Hibernacao)", false);
            }
            else
            {
                NativeWin32.ReleaseKeepAwake();
            }
        }

        private void EnableDownloadMode()
        {
            SaveCurrentConfig();
            if (_perfModeActive)
                DisablePerformanceMode("Trocado p/ Download", false);

            int cap = GetSelectedCpuCap();
            bool preventHib = F<CheckBox>("ChkPreventHibernate").IsChecked == true;
            _downloadModeActive = true;
            _modeStartTime = DateTime.Now;
            _sawActiveDownload = false;
            _lowSpeedStart = null;
            CancelPendingAction();

            SystemServices.SetDownloadCpuCap(_downloadPlanGuid, cap);
            if (preventHib)
                SystemServices.EnforceNoSleepOnPlan(_downloadPlanGuid);
            SystemServices.SetPowerPlan(_downloadPlanGuid);

            if (preventHib)
                NativeWin32.AcquireKeepAwake("WinCenter: Modo Download Ativo (Anti-Hibernacao)", false);
            else
                NativeWin32.ReleaseKeepAwake();

            if (F<CheckBox>("ChkAutoMute").IsChecked == true && !NativeWin32.GetMute())
            {
                NativeWin32.SetMute(true);
                _mutedByPanel = true;
                UpdateMuteUI();
            }

            F<Ellipse>("SideDot").Fill = BCyan;
            F<TextBlock>("SideModeLabel").Text = "Download Ativo";
            F<TextBlock>("SideModeLabel").Foreground = BWhite;

            var btn = F<Button>("BtnToggleMode");
            btn.Content = "Encerrar modo →";
            btn.Background = BCyan;
            btn.Foreground = BBlack;

            if (_trayIcon != null) _trayIcon.Text = "WinCenter — Modo Download Ativo";
            if (_trayToggleItem != null) _trayToggleItem.Text = "Encerrar Modo Download";

            UpdatePlanUI();
            UpdateFixedTimer();
            var st = F<TextBlock>("TxtAutoStatus");
            st.Text = string.Format("Modo econômico ativo (CPU máx {0}%) — {1}.",
                cap,
                preventHib ? "hibernação bloqueada (PowerRequest ativo)" : "monitoramento ligado");
            st.Foreground = BCyan;

            if (F<CheckBox>("ChkAutoMonitorOff").IsChecked == true) StartMonitorOffCountdown();
        }

        private void DisableDownloadMode(string reason, bool restoreOriginalPlan)
        {
            if (_downloadModeActive && _sessionBytes > 5242880.0)
            {
                _cfg.LastSessionText = string.Format("Última sessão ({0}): {1} · {2}",
                    DateTime.Now.ToString("dd/MM HH:mm"), SystemServices.FormatBytes(_sessionBytes), reason);
                SystemServices.SaveConfig(_cfg);
            }

            _downloadModeActive = false;
            _fixedTimerDeadline = null;
            _monitorCountdown = 0;
            CancelPendingAction();

            if (!_perfModeActive)
                NativeWin32.ReleaseKeepAwake();
            if (restoreOriginalPlan)
                SystemServices.SetPowerPlan(_originalPlanGuid);

            if (_mutedByPanel)
            {
                NativeWin32.SetMute(false);
                _mutedByPanel = false;
                UpdateMuteUI();
            }

            if (!_perfModeActive)
            {
                F<Ellipse>("SideDot").Fill = BDim;
                F<TextBlock>("SideModeLabel").Text = "Modo Normal";
                if (_trayIcon != null) _trayIcon.Text = "WinCenter — Modo Normal";
            }
            F<Button>("BtnMonitorOff").Content = "Apagar telas";

            var btn = F<Button>("BtnToggleMode");
            btn.Content = "Ativar modo →";
            btn.Background = BWhite;
            btn.Foreground = BBlack;

            if (_trayToggleItem != null) _trayToggleItem.Text = "Ativar Modo Download";

            UpdatePlanUI();
            var st = F<TextBlock>("TxtAutoStatus");
            st.Text = restoreOriginalPlan ? "Plano original restaurado." : "Modo Download pausado.";
            st.Foreground = BMuted;
        }

        // =====================================================================
        // TABS 2, 3, 4, 5 DATA LOADERS
        // =====================================================================
        private void LoadStartup()
        {
            _startupAll = SystemServices.GetStartupItems();
            ApplyStartupFilter();
        }

        private void ApplyStartupFilter()
        {
            string q = (F<TextBox>("TxtStartupSearch").Text ?? "").Trim().ToLowerInvariant();
            var filtered = new List<StartupItemModel>();
            int activeCount = 0;
            int unsignedCount = 0;

            foreach (var it in _startupAll)
            {
                if (it.IsEnabled) activeCount++;
                if (it.Signature != null && it.Signature.Contains("Não assinado")) unsignedCount++;
                if (_startupOnlyActive && !it.IsEnabled) continue;
                if (q.Length > 0 &&
                    !it.Name.ToLowerInvariant().Contains(q) &&
                    !it.Command.ToLowerInvariant().Contains(q) &&
                    !it.Source.ToLowerInvariant().Contains(q)) continue;
                filtered.Add(it);
            }

            F<DataGrid>("GridStartup").ItemsSource = filtered;
            F<TextBlock>("TxtStartupSummary").Text = string.Format("{0} itens encontrados  ·  {1} ativos  ·  {2} não assinados",
                _startupAll.Count, activeCount, unsignedCount);
            F<Button>("BtnStartFilterAll").Background = !_startupOnlyActive ? BRowBtnOn : BRowBtnOff;
            F<Button>("BtnStartFilterOn").Background  = _startupOnlyActive  ? BRowBtnOn : BRowBtnOff;
        }

        private void LoadProcesses()
        {
            _procAll = SystemServices.GetProcesses();
            ApplyProcessFilter();
        }

        private void ApplyProcessFilter()
        {
            string q = (F<TextBox>("TxtProcSearch").Text ?? "").Trim().ToLowerInvariant();
            var filtered = new List<ProcessItemModel>();
            foreach (var p in _procAll)
            {
                if (q.Length > 0 && !p.Name.ToLowerInvariant().Contains(q) && !(p.Path ?? "").ToLowerInvariant().Contains(q)) continue;
                filtered.Add(p);
            }

            if (_procSort == "CPU")       filtered.Sort((a, b) => b.CpuSec.CompareTo(a.CpuSec));
            else if (_procSort == "NAME") filtered.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            else                          filtered.Sort((a, b) => b.RamMB.CompareTo(a.RamMB));

            if (filtered.Count > 120) filtered = filtered.GetRange(0, 120);
            F<DataGrid>("GridProcs").ItemsSource = filtered;
            F<TextBlock>("TxtProcSummary").Text = string.Format("{0} processos rodando  ·  Top {1} por {2}", _procAll.Count, filtered.Count, _procSort);

            F<Button>("BtnSortRam").Background  = (_procSort == "RAM")  ? BRowBtnOn : BRowBtnOff;
            F<Button>("BtnSortCpu").Background  = (_procSort == "CPU")  ? BRowBtnOn : BRowBtnOff;
            F<Button>("BtnSortName").Background = (_procSort == "NAME") ? BRowBtnOn : BRowBtnOff;
        }

        private void LoadNetwork()
        {
            _netLoadGen++;
            int gen = _netLoadGen;
            _netAll = SystemServices.GetActiveNetworkItems();
            ApplyNetworkFilter();

            // Resolve unique uncached remote IPs asynchronously (parallel, non-blocking)
            var pendingIps = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _netAll)
            {
                if (item.Domain == "…" && seen.Add(item.RemoteAddress))
                    pendingIps.Add(item.RemoteAddress);
            }
            if (pendingIps.Count == 0) return;

            var snapshot = new List<NetworkItemModel>(_netAll);
            ThreadPool.QueueUserWorkItem(delegate
            {
                int idx = -1;
                int workers = Math.Min(6, pendingIps.Count);
                for (int w = 0; w < workers; w++)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        while (true)
                        {
                            int myIdx = Interlocked.Increment(ref idx);
                            if (myIdx >= pendingIps.Count || _netLoadGen != gen) break;
                            string ip = pendingIps[myIdx];
                            string dom = SystemServices.ResolveDomainCached(ip);
                            if (_netLoadGen != gen) break;
                            try
                            {
                                _win.Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    if (_netLoadGen != gen) return;
                                    foreach (var row in snapshot)
                                    {
                                        if (row.RemoteAddress == ip) row.Domain = dom;
                                    }
                                }));
                            }
                            catch { }
                        }
                    });
                }
            });
        }

        private void ApplyNetworkFilter()
        {
            string q = (F<TextBox>("TxtNetSearch").Text ?? "").Trim().ToLowerInvariant();
            var filtered = new List<NetworkItemModel>();
            var uniqueProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var n in _netAll)
            {
                uniqueProcs.Add(n.ProcessName);
                if (q.Length > 0 &&
                    !n.ProcessName.ToLowerInvariant().Contains(q) &&
                    !n.RemoteAddress.ToLowerInvariant().Contains(q) &&
                    !n.RemotePort.ToString().Contains(q) &&
                    !(n.Domain ?? "").ToLowerInvariant().Contains(q)) continue;
                filtered.Add(n);
            }
            F<DataGrid>("GridNet").ItemsSource = filtered;
            F<TextBlock>("TxtNetSummary").Text = string.Format("{0} conexões externas ativas  ·  {1} processos usando internet agora",
                _netAll.Count, uniqueProcs.Count);
        }

        private void ScanCleanupAsync()
        {
            if (_cleanScanInFlight) return;
            _cleanScanInFlight = true;
            var previewLbl = F<TextBlock>("TxtCleanTotalPreview");
            if (previewLbl != null) previewLbl.Text = "Calculando…";

            ThreadPool.QueueUserWorkItem(delegate
            {
                CleanupPreviewModel res = SystemServices.ScanCleanupSizes();
                _cleanScanInFlight = false;
                try
                {
                    _win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _cleanPreview = res;
                        F<CheckBox>("ChkCleanTemp").Content    = string.Format("Temporários ({0})", SystemServices.FormatBytes(res.TempBytes));
                        F<CheckBox>("ChkCleanRecycle").Content = res.RecycleItems > 0
                            ? string.Format("Lixeira ({0} · {1})", SystemServices.FormatBytes(res.RecycleBytes), res.RecycleItems)
                            : string.Format("Lixeira ({0})", SystemServices.FormatBytes(res.RecycleBytes));
                        F<CheckBox>("ChkCleanShaders").Content = string.Format("Shaders DirectX ({0})", SystemServices.FormatBytes(res.ShaderBytes));
                        F<CheckBox>("ChkCleanThumbs").Content  = string.Format("Miniaturas Explorer ({0})", SystemServices.FormatBytes(res.ThumbBytes));
                        UpdateCleanupSelectedTotal();
                    }));
                }
                catch { }
            });
        }

        private void UpdateCleanupSelectedTotal()
        {
            if (_cleanPreview == null) return;
            long total = 0;
            if (F<CheckBox>("ChkCleanTemp").IsChecked == true)    total += _cleanPreview.TempBytes;
            if (F<CheckBox>("ChkCleanRecycle").IsChecked == true) total += _cleanPreview.RecycleBytes;
            if (F<CheckBox>("ChkCleanShaders").IsChecked == true) total += _cleanPreview.ShaderBytes;
            if (F<CheckBox>("ChkCleanThumbs").IsChecked == true)  total += _cleanPreview.ThumbBytes;

            string fmt = SystemServices.FormatBytes(total);
            F<TextBlock>("TxtCleanTotalPreview").Text = "Liberável: " + fmt;
            F<Button>("BtnCleanSelected").Content = total > 0 ? ("Limpar (" + fmt + ")") : "Limpar selecionados";
        }

        private void LoadDisks()
        {
            var panel = F<UniformGrid>("DiskCardsPanel");
            panel.Children.Clear();
            var cardBg   = new SolidColorBrush(Color.FromRgb(12, 12, 15));
            var cardBd   = new SolidColorBrush(Color.FromRgb(31, 31, 38));
            var barTrack = new SolidColorBrush(Color.FromRgb(26, 26, 33));

            var disks = SystemServices.GetDisks();
            bool compact = disks.Count >= 5;
            panel.Columns = compact ? 3 : 2;
            double barMaxW = compact ? 168.0 : 260.0;

            foreach (var d in disks)
            {
                var card = new Border
                {
                    Background = cardBg,
                    BorderBrush = cardBd,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = compact ? new Thickness(10, 7, 10, 7) : new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 7, 7)
                };

                var sp = new StackPanel();
                var g = new Grid();
                g.Children.Add(new TextBlock
                {
                    Text = compact ? string.Format("{0} ({1} GB)", d.Name, d.SizeGB) : string.Format("Disco {0}  ({1} GB)", d.Name, d.SizeGB),
                    Foreground = BWhite,
                    FontSize = compact ? 11.2 : 12.0,
                    FontWeight = FontWeights.SemiBold
                });
                g.Children.Add(new TextBlock
                {
                    Text = compact ? string.Format("{0:N0}G ({1}%)", d.FreeGB, d.UsedPercent) : string.Format("{0} GB livres ({1}%)", d.FreeGB, d.UsedPercent),
                    Foreground = BMuted,
                    FontSize = compact ? 10.0 : 10.5,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
                sp.Children.Add(g);

                var track = new Border { Background = barTrack, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 6, 0, 0) };
                var fill  = new Border
                {
                    Background = d.UsedPercent >= 85 ? BCoral : BWhite,
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = Math.Max(8, Math.Round((d.UsedPercent / 100.0) * barMaxW))
                };
                track.Child = fill;
                sp.Children.Add(track);
                card.Child = sp;
                panel.Children.Add(card);
            }
        }

        // =====================================================================
        // WIRE ALL EVENTS
        // =====================================================================
        private void WireEvents()
        {
            F<Border>("HeaderDrag").MouseLeftButtonDown += delegate { _win.DragMove(); };
            F<Button>("BtnMin").Click += delegate { MinimizeToTray(); };
            F<Button>("BtnPin").Click += delegate
            {
                _win.Topmost = !_win.Topmost;
                F<Button>("BtnPin").Foreground = _win.Topmost ? BCyan : BMuted;
            };
            F<Button>("BtnClose").Click += delegate
            {
                SaveCurrentConfig();
                if (_perfModeActive) DisablePerformanceMode("Fechado pelo usuário", true);
                if (_downloadModeActive) DisableDownloadMode("Fechado pelo usuário", true);
                _win.Close();
            };

            _win.Closing += delegate
            {
                _timer.Stop();
                StopBackgroundAnimation();
                SaveCurrentConfig();
                RestoreAllBoostedPriorities();
                NativeWin32.SetHighResolutionTimer(false);
                SystemServices.RestoreDoNotDisturb(_cfg);
                NativeWin32.ReleaseKeepAwake();
                if (_downloadModeActive || _perfModeActive)
                {
                    SystemServices.SetPowerPlan(_originalPlanGuid);
                    if (_mutedByPanel) NativeWin32.SetMute(false);
                }
                if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            };

            // Navigation
            F<Button>("NavPerformance").Click += delegate { ShowTab("Performance"); };
            F<Button>("NavDownload").Click    += delegate { ShowTab("Download"); };
            F<Button>("NavStartup").Click     += delegate { ShowTab("Startup"); };
            F<Button>("NavProcesses").Click   += delegate { ShowTab("Processes"); };
            F<Button>("NavNetwork").Click     += delegate { ShowTab("Network"); };
            F<Button>("NavSystem").Click      += delegate { ShowTab("System"); };

            // Tab 1 Performance
            F<Button>("BtnTogglePerf").Click += delegate
            {
                if (_perfModeActive) DisablePerformanceMode("Encerrado manualmente", true);
                else EnablePerformanceMode();
            };
            F<StackPanel>("PingTile").MouseLeftButtonDown += delegate
            {
                var cmb = F<ComboBox>("CmbPingHost");
                cmb.SelectedIndex = (cmb.SelectedIndex == 0) ? 1 : 0;
            };
            F<ComboBox>("CmbPingHost").SelectionChanged += delegate
            {
                SaveCurrentConfig();
                ResetPingUI();
                TriggerPingSampleAsync();
            };
            F<CheckBox>("ChkPerfDnd").Click += delegate
            {
                SaveCurrentConfig();
                if (_perfModeActive)
                {
                    bool on = F<CheckBox>("ChkPerfDnd").IsChecked == true;
                    if (on) SystemServices.EnableDoNotDisturb(_cfg);
                    else SystemServices.RestoreDoNotDisturb(_cfg);
                    F<TextBlock>("TxtPerfStatus").Text = on
                        ? "✓ Não Perturbe ativado — notificações do Windows silenciadas."
                        : "Notificações do Windows reativadas.";
                    F<TextBlock>("TxtPerfStatus").Foreground = on ? BEmerald : BMuted;
                }
            };
            F<Button>("BtnPerfCloseHeavy").Click += delegate
            {
                if (_closingHeavy) return;
                var apps = SystemServices.ParseHeavyAppsList(_cfg.HeavyAppsList);
                if (apps.Count == 0)
                {
                    F<TextBlock>("TxtPerfStatus").Text = "Lista de apps pesados vazia — clique em ⚙ para configurar.";
                    F<TextBlock>("TxtPerfStatus").Foreground = BMuted;
                    return;
                }
                int running = SystemServices.CountRunningHeavyApps(apps);
                if (running == 0)
                {
                    F<TextBlock>("TxtPerfStatus").Text = "Nenhum app pesado da sua lista está rodando agora.";
                    F<TextBlock>("TxtPerfStatus").Foreground = BMuted;
                    return;
                }
                _closingHeavy = true;
                F<Button>("BtnPerfCloseHeavy").Content = "Fechando…";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    int closedApps, closedProcs;
                    double freedMB;
                    SystemServices.CloseHeavyApps(apps, out closedApps, out closedProcs, out freedMB);
                    _closingHeavy = false;
                    try
                    {
                        _win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            NativeWin32.GetMemoryGB(out _usedRamGB, out _totalRamGB);
                            UpdateHeavyAppsBadge();
                            F<TextBlock>("TxtPerfStatus").Text = freedMB > 0
                                ? string.Format("✓ Modo Foco: {0} app(s) encerrado(s) ({1} processos · ~{2:N0} MB RAM livres).", closedApps, closedProcs, freedMB)
                                : string.Format("✓ Modo Foco: {0} app(s) encerrado(s) ({1} processos).", closedApps, closedProcs);
                            F<TextBlock>("TxtPerfStatus").Foreground = BEmerald;
                        }));
                    }
                    catch { }
                });
            };
            F<Button>("BtnPerfEditHeavy").Click += delegate
            {
                string updated = HeavyAppsDialog.Show(_win, _cfg.HeavyAppsList);
                if (updated != null)
                {
                    _cfg.HeavyAppsList = updated;
                    SystemServices.SaveConfig(_cfg);
                    UpdateHeavyAppsBadge();
                    var count = SystemServices.ParseHeavyAppsList(updated).Count;
                    F<TextBlock>("TxtPerfStatus").Text = string.Format("✓ Lista de apps pesados salva ({0} itens configurados).", count);
                    F<TextBlock>("TxtPerfStatus").Foreground = BEmerald;
                }
            };
            F<Button>("BtnPerfTrimNow").Click += delegate
            {
                int count;
                double freedMB = NativeWin32.TrimWorkingSets(out count);
                NativeWin32.GetMemoryGB(out _usedRamGB, out _totalRamGB);
                F<TextBlock>("TxtPerfStatus").Text = freedMB > 0
                    ? string.Format("✓ {0:N0} MB de RAM liberados ({1} processos compactados).", freedMB, count)
                    : string.Format("✓ RAM otimizada ({0} processos analisados).", count);
                F<TextBlock>("TxtPerfStatus").Foreground = BEmerald;
            };
            F<Button>("BtnPerfGameMode").Click += delegate
            {
                bool next = !SystemServices.GetGameModeEnabled();
                SystemServices.SetGameModeEnabled(next);
                UpdateGameModeUI();
                F<TextBlock>("TxtPerfStatus").Text = next ? "✓ Modo de Jogo do Windows ativado." : "Modo de Jogo do Windows desativado.";
                F<TextBlock>("TxtPerfStatus").Foreground = next ? BEmerald : BMuted;
            };
            F<ComboBox>("CmbPerfProfile").SelectionChanged += delegate
            {
                int profIdx = F<ComboBox>("CmbPerfProfile").SelectedIndex;
                SystemServices.ConfigureMaxPerfPowerPlan(_maxPerfPlanGuid, profIdx, F<CheckBox>("ChkPerfKeepAwake").IsChecked == true);
                if (_perfModeActive)
                {
                    SystemServices.SetPowerPlan(_maxPerfPlanGuid);
                    F<TextBlock>("TxtPerfCpuSub").Text = GetPerfProfileLabel(profIdx);
                }
                SaveCurrentConfig();
            };
            F<ComboBox>("CmbPerfPriority").SelectionChanged += delegate
            {
                if (_perfModeActive && _currentBoostedPid > 0)
                {
                    RestoreSingleBoostedPid(_currentBoostedPid);
                    _currentBoostedPid = 0;
                    UpdateForegroundBoost();
                }
                SaveCurrentConfig();
            };
            F<CheckBox>("ChkPerfKeepAwake").Click += delegate
            {
                SaveCurrentConfig();
                if (_perfModeActive)
                {
                    bool on = F<CheckBox>("ChkPerfKeepAwake").IsChecked == true;
                    bool disp = F<CheckBox>("ChkPerfKeepDisplay").IsChecked == true;
                    if (on)
                    {
                        SystemServices.EnforceNoSleepOnPlan(_maxPerfPlanGuid);
                        SystemServices.SetPowerPlan(_maxPerfPlanGuid);
                        NativeWin32.AcquireKeepAwake("WinCenter: Modo Desempenho Maximo", disp);
                    }
                    else
                    {
                        NativeWin32.ReleaseKeepAwake();
                    }
                }
            };
            F<CheckBox>("ChkPerfKeepDisplay").Click += delegate
            {
                SaveCurrentConfig();
                if (_perfModeActive && F<CheckBox>("ChkPerfKeepAwake").IsChecked == true)
                {
                    bool disp = F<CheckBox>("ChkPerfKeepDisplay").IsChecked == true;
                    NativeWin32.AcquireKeepAwake("WinCenter: Modo Desempenho Maximo", disp);
                }
            };
            F<CheckBox>("ChkPerfLowLatency").Click += delegate
            {
                SaveCurrentConfig();
                if (_perfModeActive)
                {
                    NativeWin32.SetHighResolutionTimer(F<CheckBox>("ChkPerfLowLatency").IsChecked == true);
                    F<TextBlock>("TxtPerfTimerSub").Text = NativeWin32.IsHighResTimerActive ? "Timer: 1,0 ms" : "Timer: padrão";
                }
            };
            F<CheckBox>("ChkPerfBoostForeground").Click += delegate
            {
                SaveCurrentConfig();
                if (_perfModeActive)
                {
                    if (F<CheckBox>("ChkPerfBoostForeground").IsChecked == true) UpdateForegroundBoost();
                    else { RestoreAllBoostedPriorities(); F<TextBlock>("TxtPerfFocus").Text = "Auto-Boost off"; }
                }
            };
            F<CheckBox>("ChkPerfTrimRam").Click += delegate { SaveCurrentConfig(); };

            // Tab 2 Download
            F<Button>("BtnToggleMode").Click += delegate
            {
                if (_downloadModeActive) DisableDownloadMode("Encerrado manualmente", true);
                else EnableDownloadMode();
            };
            F<Button>("BtnMonitorOff").Click += delegate { StartMonitorOffCountdown(); };
            F<Button>("BtnMuteQuick").Click += delegate
            {
                NativeWin32.SetMute(!NativeWin32.GetMute());
                _mutedByPanel = false;
                UpdateMuteUI();
            };
            F<Button>("BtnCyclePlan").Click += delegate { CyclePowerPlan(); };

            F<ComboBox>("CmbCpuCap").SelectionChanged += delegate
            {
                SystemServices.SetDownloadCpuCap(_downloadPlanGuid, GetSelectedCpuCap());
                UpdatePlanUI();
                SaveCurrentConfig();
            };
            F<ComboBox>("CmbFixedTimer").SelectionChanged += delegate { UpdateFixedTimer(); };
            F<ComboBox>("CmbEndAction").SelectionChanged   += delegate { SaveCurrentConfig(); };
            F<ComboBox>("CmbIdleMinutes").SelectionChanged += delegate { SaveCurrentConfig(); };
            F<ComboBox>("CmbThreshold").SelectionChanged   += delegate { SaveCurrentConfig(); };

            F<CheckBox>("ChkPreventHibernate").Click += delegate
            {
                SaveCurrentConfig();
                if (_downloadModeActive)
                {
                    bool on = F<CheckBox>("ChkPreventHibernate").IsChecked == true;
                    ApplyDownloadAntiHibernate(on);
                    F<TextBlock>("TxtAutoStatus").Text = on
                        ? "✓ Anti-hibernação ativada (PowerRequest + plano sem hibernar)."
                        : "Anti-hibernação desativada — Windows pode suspender normalmente.";
                    F<TextBlock>("TxtAutoStatus").Foreground = on ? BCyan : BMuted;
                }
            };
            F<CheckBox>("ChkAutoMonitorOff").Click += delegate { SaveCurrentConfig(); };
            F<CheckBox>("ChkAutoIdle").Click       += delegate { SaveCurrentConfig(); };
            F<CheckBox>("ChkWaitDisk").Click       += delegate { SaveCurrentConfig(); };
            F<CheckBox>("ChkAutoMute").Click       += delegate { SaveCurrentConfig(); };
            F<CheckBox>("ChkRequireStart").Click   += delegate { SaveCurrentConfig(); };

            F<Button>("BtnSnooze").Click += delegate
            {
                CancelPendingAction();
                _lowSpeedStart = DateTime.Now.AddMinutes(10);
                if (_fixedTimerDeadline.HasValue) _fixedTimerDeadline = DateTime.Now.AddMinutes(10);
                F<TextBlock>("TxtAutoStatus").Text = "Adiado por +10 minutos.";
                F<TextBlock>("TxtAutoStatus").Foreground = BCyan;
            };
            F<Button>("BtnCancelAction").Click += delegate
            {
                CancelPendingAction();
                _fixedTimerDeadline = null;
                F<ComboBox>("CmbFixedTimer").SelectedIndex = 0;
                F<TextBlock>("TxtAutoStatus").Text = "Desligamento cancelado. PC continua ligado.";
                F<TextBlock>("TxtAutoStatus").Foreground = BMuted;
            };

            // Tab 2 Startup
            F<Button>("BtnRefreshStartup").Click += delegate { LoadStartup(); F<TextBlock>("TxtStartupMsg").Text = "Atualizado."; };
            F<TextBox>("TxtStartupSearch").TextChanged += delegate { ApplyStartupFilter(); };
            F<Button>("BtnStartFilterAll").Click += delegate { _startupOnlyActive = false; ApplyStartupFilter(); };
            F<Button>("BtnStartFilterOn").Click  += delegate { _startupOnlyActive = true; ApplyStartupFilter(); };
            F<Button>("BtnStartToggle").Click += delegate
            {
                var sel = F<DataGrid>("GridStartup").SelectedItem as StartupItemModel;
                F<TextBlock>("TxtStartupMsg").Text = SystemServices.ToggleStartupItem(sel);
                LoadStartup();
            };
            F<Button>("BtnStartOpenDir").Click += delegate
            {
                var sel = F<DataGrid>("GridStartup").SelectedItem as StartupItemModel;
                if (sel != null && !string.IsNullOrEmpty(sel.ExePath) && File.Exists(sel.ExePath))
                    Process.Start("explorer.exe", "/select,\"" + sel.ExePath + "\"");
                else F<TextBlock>("TxtStartupMsg").Text = "Arquivo local não encontrado.";
            };
            F<Button>("BtnStartHash").Click += delegate
            {
                var sel = F<DataGrid>("GridStartup").SelectedItem as StartupItemModel;
                if (sel != null && !string.IsNullOrEmpty(sel.ExePath) && File.Exists(sel.ExePath))
                {
                    Clipboard.SetText(SystemServices.ComputeSha256(sel.ExePath));
                    F<TextBlock>("TxtStartupMsg").Text = sel.Signature + " · SHA-256 copiado!";
                }
                else F<TextBlock>("TxtStartupMsg").Text = "Selecione um item com executável.";
            };
            F<Button>("BtnStartDelete").Click += delegate
            {
                var sel = F<DataGrid>("GridStartup").SelectedItem as StartupItemModel;
                if (sel == null) return;
                if (MessageBox.Show("Remover '" + sel.Name + "' da inicialização?", "Confirmar", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                {
                    F<TextBlock>("TxtStartupMsg").Text = SystemServices.RemoveStartupItem(sel);
                    LoadStartup();
                }
            };

            // Tab 3 Processes
            F<Button>("BtnRefreshProcs").Click += delegate { LoadProcesses(); F<TextBlock>("TxtProcMsg").Text = "Atualizado."; };
            F<TextBox>("TxtProcSearch").TextChanged += delegate { ApplyProcessFilter(); };
            F<Button>("BtnSortRam").Click  += delegate { _procSort = "RAM";  ApplyProcessFilter(); };
            F<Button>("BtnSortCpu").Click  += delegate { _procSort = "CPU";  ApplyProcessFilter(); };
            F<Button>("BtnSortName").Click += delegate { _procSort = "NAME"; ApplyProcessFilter(); };
            F<Button>("BtnKillProc").Click += delegate
            {
                var sel = F<DataGrid>("GridProcs").SelectedItem as ProcessItemModel;
                if (sel == null) return;
                if (MessageBox.Show("Encerrar '" + sel.Name + "' (PID " + sel.PID + ")?", "Encerrar", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                {
                    try { Process.GetProcessById(sel.PID).Kill(); F<TextBlock>("TxtProcMsg").Text = "Encerrado."; LoadProcesses(); }
                    catch { F<TextBlock>("TxtProcMsg").Text = "Protegido pelo sistema."; }
                }
            };
            F<Button>("BtnProcInspect").Click += delegate
            {
                var sel = F<DataGrid>("GridProcs").SelectedItem as ProcessItemModel;
                if (sel != null && !string.IsNullOrEmpty(sel.Path) && File.Exists(sel.Path))
                {
                    string sig = SystemServices.GetSignatureLabel(sel.Path);
                    Clipboard.SetText(SystemServices.ComputeSha256(sel.Path));
                    F<TextBlock>("TxtProcMsg").Text = sig + " · SHA-256 copiado!";
                }
                else F<TextBlock>("TxtProcMsg").Text = "Caminho protegido pelo sistema.";
            };
            F<Button>("BtnProcOpenDir").Click += delegate
            {
                var sel = F<DataGrid>("GridProcs").SelectedItem as ProcessItemModel;
                if (sel != null && !string.IsNullOrEmpty(sel.Path) && File.Exists(sel.Path))
                    Process.Start("explorer.exe", "/select,\"" + sel.Path + "\"");
                else F<TextBlock>("TxtProcMsg").Text = "Caminho inacessível.";
            };

            // Tab 4 Network
            F<Button>("BtnRefreshNet").Click += delegate { LoadNetwork(); F<TextBlock>("TxtNetMsg").Text = "Atualizado."; };
            F<TextBox>("TxtNetSearch").TextChanged += delegate { ApplyNetworkFilter(); };
            F<Button>("BtnOpenFirewall").Click += delegate { Process.Start("wf.msc"); };
            F<Button>("BtnKillNetProc").Click += delegate
            {
                var sel = F<DataGrid>("GridNet").SelectedItem as NetworkItemModel;
                if (sel == null) return;
                if (MessageBox.Show("Encerrar '" + sel.ProcessName + "' (PID " + sel.PID + ") conectado a " + sel.RemoteAddress + "?", "Encerrar", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                {
                    try { Process.GetProcessById(sel.PID).Kill(); F<TextBlock>("TxtNetMsg").Text = "Encerrado."; LoadNetwork(); }
                    catch { F<TextBlock>("TxtNetMsg").Text = "Protegido pelo sistema."; }
                }
            };
            F<Button>("BtnNetInspect").Click += delegate
            {
                var sel = F<DataGrid>("GridNet").SelectedItem as NetworkItemModel;
                if (sel != null && !string.IsNullOrEmpty(sel.Path) && File.Exists(sel.Path))
                {
                    string sig = SystemServices.GetSignatureLabel(sel.Path);
                    Clipboard.SetText(SystemServices.ComputeSha256(sel.Path));
                    F<TextBlock>("TxtNetMsg").Text = sig + " · SHA-256 copiado!";
                }
                else F<TextBlock>("TxtNetMsg").Text = "Processo protegido/kernel.";
            };
            F<Button>("BtnNetOpenDir").Click += delegate
            {
                var sel = F<DataGrid>("GridNet").SelectedItem as NetworkItemModel;
                if (sel != null && !string.IsNullOrEmpty(sel.Path) && File.Exists(sel.Path))
                    Process.Start("explorer.exe", "/select,\"" + sel.Path + "\"");
                else F<TextBlock>("TxtNetMsg").Text = "Caminho inacessível.";
            };

            // Tab 5 System
            F<CheckBox>("ChkAnimateBg").Click += delegate
            {
                SaveCurrentConfig();
                if (F<CheckBox>("ChkAnimateBg").IsChecked == true) StartBackgroundAnimation();
                else StopBackgroundAnimation();
            };
            F<Button>("BtnRefreshDisks").Click += delegate { LoadDisks(); ScanCleanupAsync(); F<TextBlock>("TxtSysLog").Text = "Discos e limpeza atualizados."; };
            F<Button>("BtnScanClean").Click    += delegate { ScanCleanupAsync(); F<TextBlock>("TxtSysLog").Text = "Recalculando espaço liberável…"; };
            F<CheckBox>("ChkCleanTemp").Click    += delegate { SaveCurrentConfig(); UpdateCleanupSelectedTotal(); };
            F<CheckBox>("ChkCleanRecycle").Click += delegate { SaveCurrentConfig(); UpdateCleanupSelectedTotal(); };
            F<CheckBox>("ChkCleanShaders").Click += delegate { SaveCurrentConfig(); UpdateCleanupSelectedTotal(); };
            F<CheckBox>("ChkCleanThumbs").Click  += delegate { SaveCurrentConfig(); UpdateCleanupSelectedTotal(); };
            F<Button>("BtnCleanSelected").Click  += delegate
            {
                bool cTemp    = F<CheckBox>("ChkCleanTemp").IsChecked == true;
                bool cRecycle = F<CheckBox>("ChkCleanRecycle").IsChecked == true;
                bool cShaders = F<CheckBox>("ChkCleanShaders").IsChecked == true;
                bool cThumbs  = F<CheckBox>("ChkCleanThumbs").IsChecked == true;
                F<Button>("BtnCleanSelected").IsEnabled = false;
                F<Button>("BtnCleanSelected").Content = "Limpando…";
                F<TextBlock>("TxtSysLog").Text = "Executando limpeza segura…";

                ThreadPool.QueueUserWorkItem(delegate
                {
                    string msg = SystemServices.CleanSelectedCategories(cTemp, cRecycle, cShaders, cThumbs);
                    try
                    {
                        _win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            F<Button>("BtnCleanSelected").IsEnabled = true;
                            F<TextBlock>("TxtSysLog").Text = msg;
                            LoadDisks();
                            ScanCleanupAsync();
                        }));
                    }
                    catch { }
                });
            };
            F<Button>("BtnFlushDns").Click     += delegate { SystemServices.RunHidden("ipconfig.exe", "/flushdns"); F<TextBlock>("TxtSysLog").Text = "✓ Cache DNS limpo com sucesso."; };
            F<Button>("BtnRestartExp").Click   += delegate
            {
                foreach (var p in Process.GetProcessesByName("explorer")) { try { p.Kill(); } catch { } }
                System.Threading.Thread.Sleep(600);
                if (Process.GetProcessesByName("explorer").Length == 0) Process.Start("explorer.exe");
                F<TextBlock>("TxtSysLog").Text = "✓ Windows Explorer reiniciado.";
            };
            F<Button>("BtnOpenDisplay").Click += delegate { Process.Start("ms-settings:display"); };
            F<Button>("BtnOpenTaskMgr").Click += delegate { Process.Start("taskmgr.exe"); };
            F<Button>("BtnOpenSec").Click     += delegate { Process.Start("windowsdefender:"); };
        }

        // =====================================================================
        // 1-SECOND TELEMETRY & AUTOMATION TICK
        // =====================================================================
        private void UpdateSparkline()
        {
            var canvas = F<Canvas>("SparkCanvas");
            if (canvas == null || canvas.ActualWidth < 20 || canvas.ActualHeight < 10) return;
            double w = canvas.ActualWidth;
            double h = canvas.ActualHeight;
            double[] vals = _speedHistory.ToArray();
            double maxV = 2.0;
            for (int i = 0; i < vals.Length; i++) if (vals[i] > maxV) maxV = vals[i];

            var ptsLine = new PointCollection();
            var ptsArea = new PointCollection();
            ptsArea.Add(new Point(0, h));
            for (int i = 0; i < vals.Length; i++)
            {
                double x = (i / (double)(vals.Length - 1)) * w;
                double y = h - ((vals[i] / maxV) * (h - 6)) - 2;
                var pt = new Point(x, y);
                ptsLine.Add(pt);
                ptsArea.Add(pt);
            }
            ptsArea.Add(new Point(w, h));
            F<Polyline>("SparkLine").Points = ptsLine;
            F<Polygon>("SparkArea").Points  = ptsArea;
        }

        private void UpdatePerfSparkline()
        {
            var canvas = F<Canvas>("PerfSparkCanvas");
            if (canvas == null || canvas.ActualWidth < 20 || canvas.ActualHeight < 10) return;
            double w = canvas.ActualWidth;
            double h = canvas.ActualHeight;
            double[] vals = _cpuHistory.ToArray();

            var ptsLine = new PointCollection();
            var ptsArea = new PointCollection();
            ptsArea.Add(new Point(0, h));
            for (int i = 0; i < vals.Length; i++)
            {
                double x = (i / (double)(vals.Length - 1)) * w;
                double clamped = Math.Max(0, Math.Min(100, vals[i]));
                double y = h - ((clamped / 100.0) * (h - 6)) - 2;
                var pt = new Point(x, y);
                ptsLine.Add(pt);
                ptsArea.Add(pt);
            }
            ptsArea.Add(new Point(w, h));
            F<Polyline>("PerfSparkLine").Points = ptsLine;
            F<Polygon>("PerfSparkArea").Points  = ptsArea;
        }

        private void OnTick(object sender, EventArgs e)
        {
            _tickCount++;

            // Periodic anti-hibernation / keep-awake heartbeat every 30s
            if ((_tickCount % 30) == 0)
            {
                if (_downloadModeActive && F<CheckBox>("ChkPreventHibernate").IsChecked == true)
                    NativeWin32.RefreshKeepAwake(false);
                else if (_perfModeActive && F<CheckBox>("ChkPerfKeepAwake").IsChecked == true)
                    NativeWin32.RefreshKeepAwake(F<CheckBox>("ChkPerfKeepDisplay").IsChecked == true);
            }

            if (_perfModeActive)
                UpdateForegroundBoost();

            // Live Ping / Jitter sample every 2s when Performance tab is visible or Performance Mode is active
            bool perfVisible = _win.IsVisible && F<Grid>("PagePerformance").Visibility == Visibility.Visible;
            if ((_tickCount % 2) == 0 && (perfVisible || _perfModeActive))
                TriggerPingSampleAsync();

            // Refresh heavy apps running badge every 4s when Performance tab is visible
            if ((_tickCount % 4) == 0 && perfVisible)
                UpdateHeavyAppsBadge();

            if (_monitorCountdown > 0)
            {
                _monitorCountdown--;
                if (_monitorCountdown > 0) F<Button>("BtnMonitorOff").Content = "Apagando (" + _monitorCountdown + "s)";
                else { F<Button>("BtnMonitorOff").Content = "Apagar telas"; NativeWin32.TurnOffMonitors(); }
            }

            DateTime now = DateTime.Now;
            double dt = (now - _lastSampleTime).TotalSeconds;
            if (dt < 0.2) dt = 1.0;
            long rxNow = SystemServices.GetTotalRxBytes();
            double delta = rxNow - _lastRxBytes;
            if (delta < 0) delta = 0;
            _lastRxBytes = rxNow;
            _lastSampleTime = now;

            double bps = delta / dt;
            double mbPerSec = bps / 1048576.0;
            double mbps = (bps * 8.0) / 1000000.0;
            double diskMBps = 0;
            int cpuPct = 0;
            try { if (_diskCounter != null) diskMBps = _diskCounter.NextValue() / 1048576.0; } catch { }
            try { if (_cpuCounter != null) cpuPct = (int)Math.Round(_cpuCounter.NextValue()); } catch { }

            if (mbPerSec > _peakMBps) _peakMBps = mbPerSec;
            if (_downloadModeActive || mbPerSec > 0.05) _sessionBytes += delta;

            if ((_tickCount % 3) == 1) NativeWin32.GetMemoryGB(out _usedRamGB, out _totalRamGB);

            // Only update visible UI controls to keep hidden/tray CPU near 0%
            if (_win.IsVisible)
            {
                F<TextBlock>("HdrTelemetry").Text = string.Format("CPU {0}%  ·  RAM {1:N1} / {2:N1} GB  ·  ↓ {3:N1} MB/s",
                    cpuPct, _usedRamGB, _totalRamGB, mbPerSec);

                // Performance telemetry
                double freeRam = Math.Max(0, _totalRamGB - _usedRamGB);
                F<TextBlock>("TxtPerfCpu").Text = string.Format("{0}%", cpuPct);
                F<TextBlock>("TxtPerfRam").Text = string.Format("{0:N1} / {1:N0} GB", _usedRamGB, _totalRamGB);
                F<TextBlock>("TxtPerfRamSub").Text = string.Format("Livre: {0:N1} GB", freeRam);
                if (_perfModeActive)
                {
                    if (F<CheckBox>("ChkPerfBoostForeground").IsChecked == true)
                        F<TextBlock>("TxtPerfFocus").Text = string.IsNullOrEmpty(_currentBoostedName) ? "Aguardando app" : _currentBoostedName;
                    else
                        F<TextBlock>("TxtPerfFocus").Text = "Auto-Boost off";
                }

                _cpuHistory.Dequeue();
                _cpuHistory.Enqueue(cpuPct);
                if (F<Grid>("PagePerformance").Visibility == Visibility.Visible) UpdatePerfSparkline();

                // Download telemetry
                F<TextBlock>("TxtSpeed").Text = string.Format("{0:N1} MB/s", mbPerSec);
                F<TextBlock>("TxtMbps").Text  = string.Format("{0:N0} Mbps", mbps);
                F<TextBlock>("TxtDisk").Text  = string.Format("{0:N1} MB/s", diskMBps);
                F<TextBlock>("TxtTotal").Text = SystemServices.FormatBytes(_sessionBytes);
                F<TextBlock>("TxtPeak").Text  = string.Format("Pico: {0:N1} MB/s", _peakMBps);

                _speedHistory.Dequeue();
                _speedHistory.Enqueue(mbPerSec);
                if (F<Grid>("PageDownload").Visibility == Visibility.Visible) UpdateSparkline();

                if (_perfModeActive)
                {
                    TimeSpan el = now - _perfStartTime;
                    F<TextBlock>("SideSubInfo").Text = string.Format("Máximo · {0:00}:{1:00}:{2:00}", (int)el.TotalHours, el.Minutes, el.Seconds);
                }
                else if (_downloadModeActive)
                {
                    TimeSpan el = now - _modeStartTime;
                    string hibTag = (F<CheckBox>("ChkPreventHibernate").IsChecked == true) ? "Acordado" : "Econômico";
                    F<TextBlock>("SideSubInfo").Text = string.Format("{0} · {1:00}:{2:00}:{3:00}", hibTag, (int)el.TotalHours, el.Minutes, el.Seconds);
                }
            }

            // Grace countdown before shutdown/sleep
            if (_pendingAction != null)
            {
                _graceSecondsLeft--;
                string lbl = _pendingAction == "shutdown" ? "Desligando o PC" :
                             _pendingAction == "sleep"    ? "Suspendendo o PC" :
                             _pendingAction == "hibernate"? "Hibernando o PC" : "Voltando ao Normal";
                if (_graceSecondsLeft > 0)
                {
                    F<TextBlock>("TxtAutoStatus").Text = lbl + " em " + _graceSecondsLeft + "s...";
                    F<TextBlock>("TxtAutoStatus").Foreground = BCoral;
                    F<Button>("BtnCancelAction").Visibility = Visibility.Visible;
                    F<Button>("BtnSnooze").Visibility = Visibility.Visible;
                    return;
                }
                else
                {
                    string act = _pendingAction;
                    CancelPendingAction();
                    if (act == "max") { DisableDownloadMode("Concluído → Normal", true); }
                    else
                    {
                        _cfg.LastSessionText = string.Format("Última sessão ({0}): {1} · {2}",
                            DateTime.Now.ToString("dd/MM HH:mm"), SystemServices.FormatBytes(_sessionBytes), lbl);
                        SystemServices.SaveConfig(_cfg);
                        NativeWin32.ReleaseKeepAwake();
                        SystemServices.SetPowerPlan(_originalPlanGuid);
                        if (_mutedByPanel) NativeWin32.SetMute(false);
                        if (act == "sleep")          NativeWin32.SetSuspendState(false, true, false);
                        else if (act == "hibernate") NativeWin32.SetSuspendState(true, true, false);
                        else if (act == "shutdown")  Process.Start("shutdown.exe", "/s /t 5 /c \"WinCenter — download concluído, desligando.\"");
                    }
                    return;
                }
            }

            // Fixed timer check
            if (_downloadModeActive && _fixedTimerDeadline.HasValue)
            {
                if ((_fixedTimerDeadline.Value - now).TotalSeconds <= 0)
                {
                    _pendingAction = "shutdown";
                    _graceSecondsLeft = 60;
                    F<Button>("BtnCancelAction").Visibility = Visibility.Visible;
                    F<Button>("BtnSnooze").Visibility = Visibility.Visible;
                    return;
                }
            }

            // Smart Network + Disk Idle Detection
            if (_downloadModeActive)
            {
                if (F<CheckBox>("ChkAutoIdle").IsChecked == true)
                {
                    double thMB = 0.5;
                    var thItem = F<ComboBox>("CmbThreshold").SelectedItem as ComboBoxItem;
                    if (thItem != null && thItem.Tag != null)
                        double.TryParse(thItem.Tag.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out thMB);

                    if (mbPerSec >= thMB)
                    {
                        _sawActiveDownload = true;
                        _lowSpeedStart = null;
                        F<TextBlock>("TxtAutoStatus").Text = string.Format("Baixando ({0:N1} MB/s) — monitorando conclusão...", mbPerSec);
                        F<TextBlock>("TxtAutoStatus").Foreground = BCyan;
                    }
                    else if (F<CheckBox>("ChkRequireStart").IsChecked != true || _sawActiveDownload)
                    {
                        if (F<CheckBox>("ChkWaitDisk").IsChecked == true && diskMBps >= 8.0)
                        {
                            _lowSpeedStart = null;
                            F<TextBlock>("TxtAutoStatus").Text = string.Format("Rede parada, SSD ativo ({0:N0} MB/s) — aguardando instalar...", diskMBps);
                            F<TextBlock>("TxtAutoStatus").Foreground = BWhite;
                        }
                        else
                        {
                            if (!_lowSpeedStart.HasValue) _lowSpeedStart = now;
                            if (_lowSpeedStart.Value > now)
                            {
                                TimeSpan sr = _lowSpeedStart.Value - now;
                                F<TextBlock>("TxtAutoStatus").Text = string.Format("Adiado — retomando em {0:00}:{1:00}", sr.Minutes, sr.Seconds);
                                F<TextBlock>("TxtAutoStatus").Foreground = BCyan;
                            }
                            else
                            {
                                int idleMin = 5;
                                var idleItem = F<ComboBox>("CmbIdleMinutes").SelectedItem as ComboBoxItem;
                                if (idleItem != null && idleItem.Tag != null) int.TryParse(idleItem.Tag.ToString(), out idleMin);
                                double leftSec = Math.Max(0, (idleMin * 60.0) - (now - _lowSpeedStart.Value).TotalSeconds);
                                if (leftSec <= 0)
                                {
                                    int endIdx = F<ComboBox>("CmbEndAction").SelectedIndex;
                                    _pendingAction = endIdx == 0 ? "shutdown" : endIdx == 1 ? "sleep" : endIdx == 2 ? "hibernate" : "max";
                                    _graceSecondsLeft = 60;
                                    F<Button>("BtnCancelAction").Visibility = Visibility.Visible;
                                    F<Button>("BtnSnooze").Visibility = Visibility.Visible;
                                }
                                else
                                {
                                    TimeSpan ts = TimeSpan.FromSeconds(leftSec);
                                    int endIdx = F<ComboBox>("CmbEndAction").SelectedIndex;
                                    string aTxt = endIdx == 0 ? "desligar" : endIdx == 1 ? "suspender" : endIdx == 2 ? "hibernar" : "voltar p/ Normal";
                                    F<TextBlock>("TxtAutoStatus").Text = string.Format("Sem tráfego — vai {0} em {1:00}:{2:00}", aTxt, ts.Minutes, ts.Seconds);
                                    F<TextBlock>("TxtAutoStatus").Foreground = BCyan;
                                }
                            }
                        }
                    }
                    else
                    {
                        F<TextBlock>("TxtAutoStatus").Text = string.Format("Aguardando tráfego > {0:N1} MB/s (ou desmarque 'Só contar após iniciar').", thMB);
                        F<TextBlock>("TxtAutoStatus").Foreground = BMuted;
                    }
                }
                else if (_fixedTimerDeadline.HasValue)
                {
                    TimeSpan rem = _fixedTimerDeadline.Value - now;
                    F<TextBlock>("TxtAutoStatus").Text = string.Format("Timer ativo: desligará em {0:00}:{1:00}:{2:00}", (int)rem.TotalHours, rem.Minutes, rem.Seconds);
                    F<TextBlock>("TxtAutoStatus").Foreground = BCyan;
                }
            }
        }
    }
}
