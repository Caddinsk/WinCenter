using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace WinCenter
{
    public static class HeavyAppsDialog
    {
        private class HeavyEntry
        {
            public string Name;
            public bool Enabled;
            public double RunningMB;
        }

        private static readonly string[] PresetApps = new[]
        {
            "chrome", "msedge", "firefox", "opera", "brave", "Discord", "Spotify",
            "EpicGamesLauncher", "EADesktop", "Battle.net", "OneDrive", "Teams", "Slack", "Notion"
        };

        public static string Show(Window owner, string currentCsv)
        {
            var enabledList = SystemServices.ParseHeavyAppsList(currentCsv);
            var enabledSet = new HashSet<string>(enabledList, StringComparer.OrdinalIgnoreCase);

            var allNames = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in enabledList) if (seen.Add(s)) allNames.Add(s);
            foreach (string s in PresetApps) if (seen.Add(s)) allNames.Add(s);

            var runningRam = SystemServices.GetRunningHeavyAppsRamMB(allNames);
            var entries = new List<HeavyEntry>();
            foreach (string name in allNames)
            {
                double mb;
                runningRam.TryGetValue(name, out mb);
                entries.Add(new HeavyEntry { Name = name, Enabled = enabledSet.Contains(name), RunningMB = mb });
            }

            string resultCsv = null;

            var dlg = new Window
            {
                Title = "Lista de Apps Pesados",
                Width = 460,
                Height = 520,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = owner,
                FontFamily = new FontFamily("Segoe UI Variable, Segoe UI")
            };

            var bBg     = new SolidColorBrush(Color.FromRgb(10, 10, 13));
            var bCard   = new SolidColorBrush(Color.FromRgb(16, 16, 21));
            var bBorder = new SolidColorBrush(Color.FromRgb(42, 42, 54));
            var bRowBd  = new SolidColorBrush(Color.FromRgb(28, 28, 36));
            var bWhite  = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            var bMuted  = new SolidColorBrush(Color.FromRgb(132, 132, 144));
            var bDim    = new SolidColorBrush(Color.FromRgb(88, 88, 100));
            var bEmer   = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            var bBlack  = new SolidColorBrush(Color.FromRgb(7, 7, 9));
            var bInput  = new SolidColorBrush(Color.FromRgb(12, 12, 16));

            var shell = new Border
            {
                Background = bBg,
                BorderBrush = bBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(10),
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Color = Colors.Black, Opacity = 0.88 }
            };

            var root = new Grid { Margin = new Thickness(18, 16, 18, 16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Header (draggable)
            var hdrGrid = new Grid { Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent };
            hdrGrid.MouseLeftButtonDown += delegate { try { dlg.DragMove(); } catch { } };
            var hdrSp = new StackPanel();
            hdrSp.Children.Add(new TextBlock { Text = "Apps pesados (Modo Foco).", Foreground = bWhite, FontSize = 18, FontWeight = FontWeights.Bold });
            hdrSp.Children.Add(new TextBlock { Text = "Marque os processos que podem ser encerrados em 1 clique ao jogar.", Foreground = bMuted, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) });
            hdrGrid.Children.Add(hdrSp);

            var btnX = new Button
            {
                Content = "✕",
                Width = 28,
                Height = 26,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Background = Brushes.Transparent,
                Foreground = bMuted,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btnX.Click += delegate { dlg.DialogResult = false; dlg.Close(); };
            hdrGrid.Children.Add(btnX);
            Grid.SetRow(hdrGrid, 0);
            root.Children.Add(hdrGrid);

            // Add custom process row
            var addGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            addGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            addGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var txtAdd = new TextBox
            {
                Background = bInput,
                Foreground = bWhite,
                CaretBrush = bWhite,
                BorderBrush = bBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                FontSize = 12,
                ToolTip = "Nome do processo (ex.: obs64, WhatsApp, Steam)"
            };
            var hint = new TextBlock
            {
                Text = "Adicionar processo (ex.: obs64, WhatsApp)...",
                Foreground = bDim,
                FontSize = 11.5,
                Margin = new Thickness(11, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            txtAdd.TextChanged += delegate { hint.Visibility = string.IsNullOrEmpty(txtAdd.Text) ? Visibility.Visible : Visibility.Collapsed; };

            var inputHost = new Grid();
            inputHost.Children.Add(txtAdd);
            inputHost.Children.Add(hint);
            Grid.SetColumn(inputHost, 0);
            addGrid.Children.Add(inputHost);

            var btnAdd = new Button
            {
                Content = "+ Adicionar",
                Background = bCard,
                Foreground = bWhite,
                BorderBrush = bBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 12, 6),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
            Grid.SetColumn(btnAdd, 2);
            addGrid.Children.Add(btnAdd);
            Grid.SetRow(addGrid, 1);
            root.Children.Add(addGrid);

            // Scrollable checklist
            var listBorder = new Border
            {
                Background = bInput,
                BorderBrush = bRowBd,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6)
            };
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var stack = new StackPanel();
            sv.Content = stack;
            listBorder.Child = sv;
            Grid.SetRow(listBorder, 2);
            root.Children.Add(listBorder);

            Action rebuildList = null;
            rebuildList = delegate
            {
                stack.Children.Clear();
                // Sort: running first, then enabled, then alphabetical
                entries.Sort(delegate(HeavyEntry a, HeavyEntry b)
                {
                    bool ar = a.RunningMB > 0;
                    bool br = b.RunningMB > 0;
                    if (ar != br) return br.CompareTo(ar);
                    if (a.Enabled != b.Enabled) return b.Enabled.CompareTo(a.Enabled);
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });

                foreach (var entry in entries)
                {
                    var item = entry;
                    var row = new Border
                    {
                        Background = bCard,
                        BorderBrush = bRowBd,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 7, 10, 7),
                        Margin = new Thickness(0, 0, 0, 5)
                    };
                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var chk = new CheckBox
                    {
                        IsChecked = item.Enabled,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 10, 0),
                        Cursor = Cursors.Hand
                    };
                    chk.Click += delegate { item.Enabled = chk.IsChecked == true; };
                    Grid.SetColumn(chk, 0);
                    g.Children.Add(chk);

                    var nameSp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    nameSp.Children.Add(new Ellipse
                    {
                        Width = 6,
                        Height = 6,
                        Fill = item.RunningMB > 0 ? bEmer : bDim,
                        Margin = new Thickness(0, 0, 8, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    nameSp.Children.Add(new TextBlock
                    {
                        Text = item.Name,
                        Foreground = bWhite,
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    Grid.SetColumn(nameSp, 1);
                    g.Children.Add(nameSp);

                    var statusTxt = new TextBlock
                    {
                        Text = item.RunningMB > 0 ? string.Format("Rodando · {0:N0} MB", item.RunningMB) : "Inativo",
                        Foreground = item.RunningMB > 0 ? bEmer : bDim,
                        FontSize = 10.5,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 10, 0)
                    };
                    Grid.SetColumn(statusTxt, 2);
                    g.Children.Add(statusTxt);

                    var btnDel = new Button
                    {
                        Content = "✕",
                        Width = 22,
                        Height = 22,
                        Background = Brushes.Transparent,
                        Foreground = bDim,
                        BorderThickness = new Thickness(0),
                        FontSize = 10,
                        Cursor = Cursors.Hand,
                        ToolTip = "Remover da lista"
                    };
                    btnDel.Click += delegate
                    {
                        entries.Remove(item);
                        rebuildList();
                    };
                    Grid.SetColumn(btnDel, 3);
                    g.Children.Add(btnDel);

                    row.Child = g;
                    stack.Children.Add(row);
                }
            };

            Action addFromInput = delegate
            {
                var parsed = SystemServices.ParseHeavyAppsList(txtAdd.Text);
                if (parsed.Count == 0) return;
                var curRam = SystemServices.GetRunningHeavyAppsRamMB(parsed);
                foreach (string nm in parsed)
                {
                    HeavyEntry existing = null;
                    foreach (var e in entries)
                    {
                        if (e.Name.Equals(nm, StringComparison.OrdinalIgnoreCase)) { existing = e; break; }
                    }
                    if (existing != null)
                    {
                        existing.Enabled = true;
                    }
                    else
                    {
                        double mb;
                        curRam.TryGetValue(nm, out mb);
                        entries.Add(new HeavyEntry { Name = nm, Enabled = true, RunningMB = mb });
                    }
                }
                txtAdd.Text = "";
                rebuildList();
            };

            btnAdd.Click += delegate { addFromInput(); };
            txtAdd.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { addFromInput(); e.Handled = true; }
            };

            rebuildList();

            // Footer buttons
            var foot = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            var leftBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };

            var btnReset = new Button
            {
                Content = "Restaurar padrão",
                Background = bCard,
                Foreground = bMuted,
                BorderBrush = bBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 7, 12, 7),
                FontSize = 11.5,
                Cursor = Cursors.Hand
            };
            btnReset.Click += delegate
            {
                entries.Clear();
                var defList = SystemServices.ParseHeavyAppsList(AppConfig.DefaultHeavyApps);
                var ram = SystemServices.GetRunningHeavyAppsRamMB(defList);
                foreach (string nm in defList)
                {
                    double mb;
                    ram.TryGetValue(nm, out mb);
                    entries.Add(new HeavyEntry { Name = nm, Enabled = true, RunningMB = mb });
                }
                rebuildList();
            };
            leftBtns.Children.Add(btnReset);
            foot.Children.Add(leftBtns);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnCancel = new Button
            {
                Content = "Cancelar",
                Background = Brushes.Transparent,
                Foreground = bMuted,
                BorderBrush = bBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(13, 7, 13, 7),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand
            };
            btnCancel.Click += delegate { dlg.DialogResult = false; dlg.Close(); };

            var btnSave = new Button
            {
                Content = "Salvar lista →",
                Background = bWhite,
                Foreground = bBlack,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(16, 7, 16, 7),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand
            };
            btnSave.Click += delegate
            {
                var chosen = new List<string>();
                foreach (var e in entries) if (e.Enabled) chosen.Add(e.Name);
                resultCsv = string.Join(",", chosen.ToArray());
                dlg.DialogResult = true;
                dlg.Close();
            };

            rightBtns.Children.Add(btnCancel);
            rightBtns.Children.Add(btnSave);
            foot.Children.Add(rightBtns);
            Grid.SetRow(foot, 3);
            root.Children.Add(foot);

            shell.Child = root;
            dlg.Content = shell;
            dlg.ShowDialog();
            return resultCsv;
        }
    }
}
