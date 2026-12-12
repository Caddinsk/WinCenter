using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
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
        private WinForms.ToolStripMenuItem _trayToggleItem;

        // Animated background state
        private Canvas _animCanvas;
        private readonly List<FrameworkElement> _animDots = new List<FrameworkElement>();
        private bool _animRunning;

        // Power & telemetry state
        private string _originalPlanGuid;
        private string _downloadPlanGuid;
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

        // Brushes
        private static readonly SolidColorBrush BWhite     = new SolidColorBrush(Color.FromRgb(255, 255, 255));
        private static readonly SolidColorBrush BBlack     = new SolidColorBrush(Color.FromRgb(7, 7, 9));
        private static readonly SolidColorBrush BMuted     = new SolidColorBrush(Color.FromRgb(132, 132, 144));
        private static readonly SolidColorBrush BDim       = new SolidColorBrush(Color.FromRgb(108, 108, 120));
        private static readonly SolidColorBrush BCyan      = new SolidColorBrush(Color.FromRgb(0, 212, 255));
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
            for (int i = 0; i < 60; i++) _speedHistory.Enqueue(0.0);

            // Init performance counters safely
            try { _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total"); _cpuCounter.NextValue(); } catch { }
            try { _diskCounter = new PerformanceCounter("PhysicalDisk", "Disk Bytes/sec", "_Total"); _diskCounter.NextValue(); } catch { }
            NativeWin32.GetMemoryGB(out _usedRamGB, out _totalRamGB);

            // Portable power plan detection
            _downloadPlanGuid = SystemServices.EnsureDownloadPowerPlan(GetCpuCapFromIndex(_cfg.CpuCapIndex));
            string currentPlan = SystemServices.GetActivePowerPlanGuid();
            if (!string.IsNullOrEmpty(_cfg.OriginalPlanGuid) &&
                _cfg.OriginalPlanGuid != _downloadPlanGuid &&
                _cfg.OriginalPlanGuid != SystemServices.GUID_POWER_SAVER)
            {
                _originalPlanGuid = _cfg.OriginalPlanGuid;
            }
            else if (currentPlan != _downloadPlanGuid && currentPlan != SystemServices.GUID_POWER_SAVER)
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
            ShowTab("Download");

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

                            _trayToggleItem = new WinForms.ToolStripMenuItem("Ativar Modo Download");
                            _trayToggleItem.Click += delegate
                            {
                                _win.Dispatcher.Invoke(new Action(delegate
                                {
                                    if (_downloadModeActive) DisableDownloadMode("Encerrado pela bandeja");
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
                                    if (_downloadModeActive) DisableDownloadMode("Fechado pela bandeja");
                                    _win.Close();
                                }));
                            };

                            menu.Items.Add(openItem);
                            menu.Items.Add(new WinForms.ToolStripSeparator());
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
            for (int i = 0; i < 54; i++)
            {
                double x = rnd.Next(1, 21) * 44 + 10;
                double y = rnd.Next(0, 14) * 44 + 10;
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
            F<CheckBox>("ChkAutoMonitorOff").IsChecked = _cfg.AutoMonitorOff;
            F<CheckBox>("ChkAutoIdle").IsChecked       = _cfg.AutoIdle;
            F<CheckBox>("ChkWaitDisk").IsChecked       = _cfg.WaitDisk;
            F<CheckBox>("ChkAutoMute").IsChecked       = _cfg.AutoMute;
            F<CheckBox>("ChkRequireStart").IsChecked   = _cfg.RequireStart;
            F<CheckBox>("ChkAnimateBg").IsChecked      = _cfg.AnimateBg;

            var cmbEnd = F<ComboBox>("CmbEndAction");
            if (_cfg.EndActionIndex >= 0 && _cfg.EndActionIndex < cmbEnd.Items.Count) cmbEnd.SelectedIndex = _cfg.EndActionIndex;
            var cmbIdle = F<ComboBox>("CmbIdleMinutes");
            if (_cfg.IdleMinIndex >= 0 && _cfg.IdleMinIndex < cmbIdle.Items.Count) cmbIdle.SelectedIndex = _cfg.IdleMinIndex;
            var cmbTh = F<ComboBox>("CmbThreshold");
            if (_cfg.ThresholdIndex >= 0 && _cfg.ThresholdIndex < cmbTh.Items.Count) cmbTh.SelectedIndex = _cfg.ThresholdIndex;
            var cmbCpu = F<ComboBox>("CmbCpuCap");
            if (_cfg.CpuCapIndex >= 0 && _cfg.CpuCapIndex < cmbCpu.Items.Count) cmbCpu.SelectedIndex = _cfg.CpuCapIndex;

            if (!string.IsNullOrEmpty(_cfg.LastSessionText))
                F<TextBlock>("TxtAutoStatus").Text = _cfg.LastSessionText;
        }

        private void SaveCurrentConfig()
        {
            _cfg.AutoMonitorOff = F<CheckBox>("ChkAutoMonitorOff").IsChecked == true;
            _cfg.AutoIdle       = F<CheckBox>("ChkAutoIdle").IsChecked == true;
            _cfg.WaitDisk       = F<CheckBox>("ChkWaitDisk").IsChecked == true;
            _cfg.AutoMute       = F<CheckBox>("ChkAutoMute").IsChecked == true;
            _cfg.RequireStart   = F<CheckBox>("ChkRequireStart").IsChecked == true;
            _cfg.AnimateBg      = F<CheckBox>("ChkAnimateBg").IsChecked == true;
            _cfg.EndActionIndex = F<ComboBox>("CmbEndAction").SelectedIndex;
            _cfg.IdleMinIndex   = F<ComboBox>("CmbIdleMinutes").SelectedIndex;
            _cfg.ThresholdIndex = F<ComboBox>("CmbThreshold").SelectedIndex;
            _cfg.CpuCapIndex    = F<ComboBox>("CmbCpuCap").SelectedIndex;
            SystemServices.SaveConfig(_cfg);
        }

        private void UpdatePlanUI()
        {
            string cur = SystemServices.GetActivePowerPlanGuid();
            string name = SystemServices.GetPlanDisplayName(cur, _downloadPlanGuid, GetSelectedCpuCap());
            F<Button>("BtnCyclePlan").Content = "Plano: " + name;
            if (!_downloadModeActive)
                F<TextBlock>("SideSubInfo").Text = name + " · 00:00:00";
        }

        private void UpdateMuteUI()
        {
            F<Button>("BtnMuteQuick").Content = NativeWin32.GetMute() ? "Som: Mudo" : "Som: On";
        }

        private void ShowTab(string tab)
        {
            var map = new Dictionary<string, object[]>
            {
                { "Download",  new object[] { F<Grid>("PageDownload"),  F<Button>("NavDownload"),  F<Ellipse>("DotDownload") } },
                { "Startup",   new object[] { F<Grid>("PageStartup"),   F<Button>("NavStartup"),   F<Ellipse>("DotStartup") } },
                { "Processes", new object[] { F<Grid>("PageProcesses"), F<Button>("NavProcesses"), F<Ellipse>("DotProcesses") } },
                { "Network",   new object[] { F<Grid>("PageNetwork"),   F<Button>("NavNetwork"),   F<Ellipse>("DotNetwork") } },
                { "System",    new object[] { F<Grid>("PageSystem"),    F<Button>("NavSystem"),    F<Ellipse>("DotSystem") } }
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

            if (tab == "Startup"   && _startupAll.Count == 0) LoadStartup();
            if (tab == "Processes" && _procAll.Count == 0)    LoadProcesses();
            if (tab == "Network"   && _netAll.Count == 0)     LoadNetwork();
            if (tab == "System"    && F<UniformGrid>("DiskCardsPanel").Children.Count == 0) LoadDisks();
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

        private void EnableDownloadMode()
        {
            SaveCurrentConfig();
            int cap = GetSelectedCpuCap();
            _downloadModeActive = true;
            _modeStartTime = DateTime.Now;
            _sawActiveDownload = false;
            _lowSpeedStart = null;
            CancelPendingAction();

            SystemServices.SetDownloadCpuCap(_downloadPlanGuid, cap);
            SystemServices.SetPowerPlan(_downloadPlanGuid);
            NativeWin32.SetThreadExecutionState(NativeWin32.ES_CONTINUOUS | NativeWin32.ES_SYSTEM_REQUIRED);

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
            st.Text = string.Format("Modo econômico ativo (CPU máx {0}%) — PC acordado e monitoramento ligado.", cap);
            st.Foreground = BCyan;

            if (F<CheckBox>("ChkAutoMonitorOff").IsChecked == true) StartMonitorOffCountdown();
        }

        private void DisableDownloadMode(string reason)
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

            NativeWin32.SetThreadExecutionState(NativeWin32.ES_CONTINUOUS);
            SystemServices.SetPowerPlan(_originalPlanGuid);

            if (_mutedByPanel)
            {
                NativeWin32.SetMute(false);
                _mutedByPanel = false;
                UpdateMuteUI();
            }

            F<Ellipse>("SideDot").Fill = BDim;
            F<TextBlock>("SideModeLabel").Text = "Modo Normal";
            F<Button>("BtnMonitorOff").Content = "Apagar telas";

            var btn = F<Button>("BtnToggleMode");
            btn.Content = "Ativar modo →";
            btn.Background = BWhite;
            btn.Foreground = BBlack;

            if (_trayIcon != null) _trayIcon.Text = "WinCenter — Modo Normal";
            if (_trayToggleItem != null) _trayToggleItem.Text = "Ativar Modo Download";

            UpdatePlanUI();
            var st = F<TextBlock>("TxtAutoStatus");
            st.Text = "Plano original restaurado.";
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
            _netAll = SystemServices.GetActiveNetworkItems();
            ApplyNetworkFilter();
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
                    !n.RemotePort.ToString().Contains(q)) continue;
                filtered.Add(n);
            }
            F<DataGrid>("GridNet").ItemsSource = filtered;
            F<TextBlock>("TxtNetSummary").Text = string.Format("{0} conexões externas ativas  ·  {1} processos usando internet agora",
                _netAll.Count, uniqueProcs.Count);
        }

        private void LoadDisks()
        {
            var panel = F<UniformGrid>("DiskCardsPanel");
            panel.Children.Clear();
            var cardBg   = new SolidColorBrush(Color.FromRgb(12, 12, 15));
            var cardBd   = new SolidColorBrush(Color.FromRgb(31, 31, 38));
            var barTrack = new SolidColorBrush(Color.FromRgb(26, 26, 33));

            foreach (var d in SystemServices.GetDisks())
            {
                var card = new Border
                {
                    Background = cardBg,
                    BorderBrush = cardBd,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 8, 8)
                };

                var sp = new StackPanel();
                var g = new Grid();
                g.Children.Add(new TextBlock { Text = string.Format("Disco {0}  ({1} GB)", d.Name, d.SizeGB), Foreground = BWhite, FontSize = 12, FontWeight = FontWeights.SemiBold });
                g.Children.Add(new TextBlock { Text = string.Format("{0} GB livres ({1}%)", d.FreeGB, d.UsedPercent), Foreground = BMuted, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right });
                sp.Children.Add(g);

                var track = new Border { Background = barTrack, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 0) };
                var fill  = new Border
                {
                    Background = d.UsedPercent >= 85 ? BCoral : BWhite,
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = Math.Max(8, Math.Round((d.UsedPercent / 100.0) * 260))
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
                if (_downloadModeActive) DisableDownloadMode("Fechado pelo usuário");
                _win.Close();
            };

            _win.Closing += delegate
            {
                _timer.Stop();
                StopBackgroundAnimation();
                SaveCurrentConfig();
                if (_downloadModeActive)
                {
                    NativeWin32.SetThreadExecutionState(NativeWin32.ES_CONTINUOUS);
                    SystemServices.SetPowerPlan(_originalPlanGuid);
                    if (_mutedByPanel) NativeWin32.SetMute(false);
                }
                if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            };

            // Navigation
            F<Button>("NavDownload").Click  += delegate { ShowTab("Download"); };
            F<Button>("NavStartup").Click   += delegate { ShowTab("Startup"); };
            F<Button>("NavProcesses").Click += delegate { ShowTab("Processes"); };
            F<Button>("NavNetwork").Click   += delegate { ShowTab("Network"); };
            F<Button>("NavSystem").Click    += delegate { ShowTab("System"); };

            // Tab 1 Download
            F<Button>("BtnToggleMode").Click += delegate
            {
                if (_downloadModeActive) DisableDownloadMode("Encerrado manualmente");
                else EnableDownloadMode();
            };
            F<Button>("BtnMonitorOff").Click += delegate { StartMonitorOffCountdown(); };
            F<Button>("BtnMuteQuick").Click += delegate
            {
                NativeWin32.SetMute(!NativeWin32.GetMute());
                _mutedByPanel = false;
                UpdateMuteUI();
            };
            F<Button>("BtnCyclePlan").Click += delegate
            {
                string cur = SystemServices.GetActivePowerPlanGuid();
                if (cur == _originalPlanGuid) SystemServices.SetPowerPlan(SystemServices.GUID_BALANCED);
                else if (cur == SystemServices.GUID_BALANCED) { SystemServices.SetDownloadCpuCap(_downloadPlanGuid, GetSelectedCpuCap()); SystemServices.SetPowerPlan(_downloadPlanGuid); }
                else { if (_downloadModeActive) DisableDownloadMode("Alternado p/ Normal"); else SystemServices.SetPowerPlan(_originalPlanGuid); }
                UpdatePlanUI();
            };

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
            F<Button>("BtnRefreshDisks").Click += delegate { LoadDisks(); F<TextBlock>("TxtSysLog").Text = "Discos atualizados."; };
            F<Button>("BtnCleanTemp").Click    += delegate { F<TextBlock>("TxtSysLog").Text = SystemServices.CleanTempFiles(); LoadDisks(); };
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

        private void OnTick(object sender, EventArgs e)
        {
            _tickCount++;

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

                F<TextBlock>("TxtSpeed").Text = string.Format("{0:N1} MB/s", mbPerSec);
                F<TextBlock>("TxtMbps").Text  = string.Format("{0:N0} Mbps", mbps);
                F<TextBlock>("TxtDisk").Text  = string.Format("{0:N1} MB/s", diskMBps);
                F<TextBlock>("TxtTotal").Text = SystemServices.FormatBytes(_sessionBytes);
                F<TextBlock>("TxtPeak").Text  = string.Format("Pico: {0:N1} MB/s", _peakMBps);

                _speedHistory.Dequeue();
                _speedHistory.Enqueue(mbPerSec);
                if (F<Grid>("PageDownload").Visibility == Visibility.Visible) UpdateSparkline();

                if (_downloadModeActive)
                {
                    TimeSpan el = now - _modeStartTime;
                    F<TextBlock>("SideSubInfo").Text = string.Format("Econômico · {0:00}:{1:00}:{2:00}", (int)el.TotalHours, el.Minutes, el.Seconds);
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
                    if (act == "max") { DisableDownloadMode("Concluído → Normal"); }
                    else
                    {
                        _cfg.LastSessionText = string.Format("Última sessão ({0}): {1} · {2}",
                            DateTime.Now.ToString("dd/MM HH:mm"), SystemServices.FormatBytes(_sessionBytes), lbl);
                        SystemServices.SaveConfig(_cfg);
                        NativeWin32.SetThreadExecutionState(NativeWin32.ES_CONTINUOUS);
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
