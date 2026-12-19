using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using OledCare.App.Interop;
using OledCare.App.Services;
using OledCare.Core.Logic;
using OledCare.Core.Models;
using OledCare.Core.Storage;

namespace OledCare.App.Windows;

public partial class MainWindow : Window
{
    private readonly App _app;
    private readonly ProtectionOrchestrator _orchestrator;
    private readonly StaticUiGuardService _staticUiGuard;
    private readonly StartupService _startupService;
    private readonly SystemActivityService _systemService;

    private bool _isUiReady;
    private bool _isBindingUi;
    private DateTime _lastDashboardRefreshUtc = DateTime.MinValue;
    private string _activePage = "Dashboard";

    public MainWindow(
        App app,
        ProtectionOrchestrator orchestrator,
        StaticUiGuardService staticUiGuard,
        StartupService startupService,
        SystemActivityService systemService)
    {
        InitializeComponent();
        _app = app;
        _orchestrator = orchestrator;
        _staticUiGuard = staticUiGuard;
        _startupService = startupService;
        _systemService = systemService;

        SourceInitialized += (_, _) =>
        {
            nint hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyDarkTitleBar(hwnd);
        };

        Closing += OnWindowClosing;
        _orchestrator.StateUpdated += OnOrchestratorStateUpdated;

        BindAllControls();
        RefreshDisplayCombos();
        RefreshDashboard();
        RefreshDisplaysPage();
        RefreshStaticUiPage();
        RefreshRunningApps();
        _isUiReady = true;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_app.IsExplicitExit && _orchestrator.Settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (PageDashboard is null)
        {
            return;
        }

        PageDashboard.Visibility = NavDashboard.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageDisplays.Visibility = NavDisplays.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageProtection.Visibility = NavProtection.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageStaticUi.Visibility = NavStaticUi.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageSmartPause.Visibility = NavSmartPause.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageUsage.Visibility = NavUsage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageMaintenance.Visibility = NavMaintenance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        _activePage = NavDashboard.IsChecked == true ? "Dashboard"
            : NavDisplays.IsChecked == true ? "Displays"
            : NavProtection.IsChecked == true ? "Protection"
            : NavStaticUi.IsChecked == true ? "StaticUi"
            : NavSmartPause.IsChecked == true ? "SmartPause"
            : NavUsage.IsChecked == true ? "Usage"
            : NavMaintenance.IsChecked == true ? "Maintenance"
            : "Settings";

        switch (_activePage)
        {
            case "Dashboard": RefreshDashboard(); break;
            case "Displays": RefreshDisplaysPage(); break;
            case "StaticUi": RefreshStaticUiPage(); break;
            case "SmartPause": RefreshSmartPausePage(); break;
            case "Usage": RefreshUsagePage(); break;
            case "Maintenance": RefreshDisplayCombos(); break;
            case "Settings": BindSettingsPage(); break;
        }
    }

    private void OnOrchestratorStateUpdated(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if ((now - _lastDashboardRefreshUtc).TotalMilliseconds < 750)
        {
            return;
        }

        _lastDashboardRefreshUtc = now;
        Dispatcher.BeginInvoke(() =>
        {
            if (_activePage == "Dashboard")
            {
                RefreshDashboard();
            }
            else if (_activePage == "Usage")
            {
                RefreshUsagePage();
            }
            else if (_activePage == "Protection")
            {
                PixelShiftTrackedText.Text = $"{_orchestrator.TrackedPixelShiftWindows} window(s) currently tracked";
            }
            else if (_activePage == "SmartPause")
            {
                UpdateManualPauseStatusText();
            }
        });
    }

    private void BindAllControls()
    {
        _isBindingUi = true;
        try
        {
            var s = _orchestrator.Settings;
            MasterProtectionToggle.IsChecked = s.ProtectionEnabled;
            IndependentIdleToggle.IsChecked = s.IndependentPerDisplayIdle;
            SelectComboByTag(ScreensaverModeCombo, s.ScreensaverMode.ToString());
            DeadzoneSlider.Value = s.MouseJitterDeadzonePx;
            DeadzoneValueText.Text = $"{s.MouseJitterDeadzonePx} px";

            AcDimDelaySlider.Value = s.AcProfile.DimDelaySeconds;
            AcDimDelayText.Text = $"{s.AcProfile.DimDelaySeconds}s";
            AcBlackoutDelaySlider.Value = s.AcProfile.BlackoutDelaySeconds;
            AcBlackoutDelayText.Text = $"{s.AcProfile.BlackoutDelaySeconds}s";
            AcDimOpacitySlider.Value = Math.Round(s.AcProfile.DimOpacity * 100);
            AcDimOpacityText.Text = $"{Math.Round(s.AcProfile.DimOpacity * 100):0}%";
            AcHwDimToggle.IsChecked = s.AcProfile.HardwareBacklightDimEnabled;
            AcHwDimPercentSlider.Value = s.AcProfile.HardwareBacklightDimPercent;
            AcHwDimPercentText.Text = $"{s.AcProfile.HardwareBacklightDimPercent}%";

            BatDimDelaySlider.Value = s.BatteryProfile.DimDelaySeconds;
            BatDimDelayText.Text = $"{s.BatteryProfile.DimDelaySeconds}s";
            BatBlackoutDelaySlider.Value = s.BatteryProfile.BlackoutDelaySeconds;
            BatBlackoutDelayText.Text = $"{s.BatteryProfile.BlackoutDelaySeconds}s";
            BatDimOpacitySlider.Value = Math.Round(s.BatteryProfile.DimOpacity * 100);
            BatDimOpacityText.Text = $"{Math.Round(s.BatteryProfile.DimOpacity * 100):0}%";
            BatHwDimToggle.IsChecked = s.BatteryProfile.HardwareBacklightDimEnabled;
            BatHwDimPercentSlider.Value = s.BatteryProfile.HardwareBacklightDimPercent;
            BatHwDimPercentText.Text = $"{s.BatteryProfile.HardwareBacklightDimPercent}%";

            FocusDimToggle.IsChecked = s.FocusDimEnabled;
            FocusDimOpacitySlider.Value = Math.Round(s.FocusDimOpacity * 100);
            FocusDimOpacityText.Text = $"{Math.Round(s.FocusDimOpacity * 100):0}%";

            PixelShiftToggle.IsChecked = s.PixelShiftEnabled;
            PixelShiftRadiusSlider.Value = s.PixelShiftRadiusPx;
            PixelShiftRadiusText.Text = $"{s.PixelShiftRadiusPx} px";
            PixelShiftIntervalSlider.Value = s.PixelShiftIntervalSeconds;
            PixelShiftIntervalText.Text = $"{s.PixelShiftIntervalSeconds}s";
            PixelShiftIdleSlider.Value = s.PixelShiftIdleThresholdSeconds;
            PixelShiftIdleText.Text = $"{s.PixelShiftIdleThresholdSeconds}s";
            PixelShiftTrackedText.Text = $"{_orchestrator.TrackedPixelShiftWindows} window(s) currently tracked";

            PauseFullscreenToggle.IsChecked = s.PauseOnFullscreen;
            PauseMediaToggle.IsChecked = s.PauseOnMediaOrCall;
            GameModeToggle.IsChecked = s.GameModeEnabled;
            RefreshWhitelistBox();
            UpdateManualPauseStatusText();

            RestReminderToggle.IsChecked = s.RestReminderEnabled;
            RestHoursSlider.Value = s.RestReminderHours;
            RestHoursText.Text = $"{s.RestReminderHours:0.0} h";
            RestResetMinutesSlider.Value = s.RestAutoResetMinutes;
            RestResetMinutesText.Text = $"{s.RestAutoResetMinutes} min";

            BindSettingsPage();
        }
        finally
        {
            _isBindingUi = false;
        }
    }

    private void BindSettingsPage()
    {
        bool prev = _isBindingUi;
        _isBindingUi = true;
        try
        {
            var s = _orchestrator.Settings;
            StartWithWindowsToggle.IsChecked = _startupService.IsEnabled();
            MinimizeToTrayToggle.IsChecked = s.MinimizeToTrayOnClose;
            ExcludeCaptureToggle.IsChecked = s.ExcludeOverlaysFromCapture;
            HotkeyStatusText.Text = _app.IsHotkeyRegistered
                ? "Global Emergency Hotkey (Ctrl+Alt+Shift+O): Active"
                : "Global Emergency Hotkey (Ctrl+Alt+Shift+O): Unavailable (in use by another app)";
            HotkeyStatusText.Foreground = (Brush)FindResource(_app.IsHotkeyRegistered ? "OledAccentBrush" : "OledWarningBrush");
        }
        finally
        {
            _isBindingUi = prev;
        }
    }

    private void RefreshDashboard()
    {
        bool prev = _isBindingUi;
        _isBindingUi = true;
        MasterProtectionToggle.IsChecked = _orchestrator.Settings.ProtectionEnabled;
        _isBindingUi = prev;

        var pwr = _orchestrator.PowerStatus;
        PowerBadgeText.Text = pwr.IsOnBattery ? $"Battery {pwr.BatteryPercent}%" : "AC Power";
        PowerBadgeText.Foreground = new SolidColorBrush(pwr.IsOnBattery ? Color.FromRgb(251, 191, 36) : Color.FromRgb(16, 185, 129));

        int oledCount = _orchestrator.Displays.Count(_orchestrator.Settings.IsDisplayOled);
        if (!_orchestrator.Settings.ProtectionEnabled)
        {
            StatusHeadlineText.Text = "Protection Disabled";
            StatusDetailText.Text = "Toggle Protection on to resume idle dimming and blackout.";
            StatusDot.Fill = (Brush)FindResource("OledDangerBrush");
        }
        else if (_orchestrator.IsPausedManually)
        {
            StatusHeadlineText.Text = "Paused Manually";
            StatusDetailText.Text = _orchestrator.IsPausedUntilRestart
                ? "Protection paused until OledCare restarts."
                : $"Paused until {_orchestrator.ManualPauseUntilUtc?.ToLocalTime():HH:mm}.";
            StatusDot.Fill = (Brush)FindResource("OledWarningBrush");
        }
        else if (_orchestrator.Settings.GameModeEnabled)
        {
            StatusHeadlineText.Text = "Game Mode Active";
            StatusDetailText.Text = "All idle dimming and blackout overlays are temporarily paused.";
            StatusDot.Fill = (Brush)FindResource("OledWarningBrush");
        }
        else
        {
            StatusHeadlineText.Text = oledCount > 0 ? "Protection Active" : "No Displays Marked OLED";
            StatusDetailText.Text = oledCount > 0
                ? $"Actively protecting {oledCount} of {_orchestrator.Displays.Count} display(s)."
                : "Open Displays to toggle which monitor(s) should receive OLED protection.";
            StatusDot.Fill = (Brush)FindResource(oledCount > 0 ? "OledAccentBrush" : "OledWarningBrush");
        }

        DashboardDisplaysPanel.Children.Clear();
        foreach (var d in _orchestrator.Displays)
        {
            bool isOled = _orchestrator.Settings.IsDisplayOled(d);
            var st = _orchestrator.GetRuntimeState(d.HardwareId);
            var usage = _orchestrator.UsageStats.GetOrCreate(d.HardwareId, d.DisplayTitle);

            var card = CreateCardBorder();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock
            {
                Text = d.DisplayTitle,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold
            });
            titleRow.Children.Add(CreatePill(isOled ? "OLED" : "Standard", isOled ? "#0D2A20" : "#1A1A22", isOled ? "#10B981" : "#8E8E98"));
            if (d.IsPrimary)
            {
                titleRow.Children.Add(CreatePill("Primary", "#161B26", "#93C5FD"));
            }
            left.Children.Add(titleRow);

            left.Children.Add(new TextBlock
            {
                Text = $"{d.ResolutionSummary} · {d.OutputTechnology} · EDID {d.EdidManufacturer} · {d.Bounds}",
                Style = (Style)FindResource("MutedTextStyle"),
                Margin = new Thickness(0, 4, 0, 0)
            });

            var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            string stageText = !isOled
                ? "Unprotected"
                : st.PauseReason != PauseReason.None
                    ? $"Paused ({st.PauseDetail})"
                    : $"{st.Stage} · Idle {st.IdleSeconds:0}s";
            right.Children.Add(new TextBlock
            {
                Text = stageText,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = new SolidColorBrush(st.Stage == IdleStage.Blackout
                    ? Color.FromRgb(16, 185, 129)
                    : st.PauseReason != PauseReason.None
                        ? Color.FromRgb(251, 191, 36)
                        : Color.FromRgb(228, 228, 231))
            });
            right.Children.Add(new TextBlock
            {
                Text = $"Cycle: {usage.CurrentCycleActiveMinutes / 60.0:0.00}h" + (st.RestReminderDue ? " (Rest Due)" : ""),
                Style = (Style)FindResource("MutedTextStyle"),
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 2, 0, 0)
            });

            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            card.Child = grid;
            DashboardDisplaysPanel.Children.Add(card);
        }

        ActivityLogPanel.Children.Clear();
        if (_orchestrator.RecentLog.Count == 0)
        {
            ActivityLogPanel.Children.Add(new TextBlock { Text = "No activity recorded yet.", Style = (Style)FindResource("MutedTextStyle") });
        }
        else
        {
            foreach (var entry in _orchestrator.RecentLog.Take(8))
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new TextBlock
                {
                    Text = entry.TimestampLocal.ToString("HH:mm:ss"),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    Foreground = (Brush)FindResource("OledTextMutedBrush"),
                    Width = 72
                });
                row.Children.Add(new TextBlock
                {
                    Text = entry.Message,
                    FontSize = 12,
                    Foreground = (Brush)FindResource("OledTextSecondaryBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                ActivityLogPanel.Children.Add(row);
            }
        }
    }

    private void RefreshDisplaysPage()
    {
        DisplaysConfigPanel.Children.Clear();
        foreach (var d in _orchestrator.Displays)
        {
            var card = CreateCardBorder();
            var stack = new StackPanel();

            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock { Text = d.DisplayTitle, FontSize = 15, FontWeight = FontWeights.SemiBold });
            if (d.IsInternal) titleRow.Children.Add(CreatePill("Internal Panel", "#12261E", "#6EE7B7"));
            if (d.LikelyOled) titleRow.Children.Add(CreatePill("Likely OLED", "#1F2612", "#BEF264"));
            info.Children.Add(titleRow);

            info.Children.Add(new TextBlock
            {
                Text = $"{d.DeviceName} · {d.ResolutionSummary} · DPI {Math.Round(d.DpiScale * 100)}% · {d.OutputTechnology}",
                Style = (Style)FindResource("MutedTextStyle"),
                Margin = new Thickness(0, 4, 0, 0)
            });
            info.Children.Add(new TextBlock
            {
                Text = $"EDID: {d.EdidManufacturer} / 0x{d.EdidProductCode:X4} · Bounds: {d.Bounds} · WorkArea: {d.WorkArea}",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                Foreground = (Brush)FindResource("OledTextMutedBrush"),
                Margin = new Thickness(0, 3, 0, 0)
            });

            var oledToggle = new CheckBox
            {
                Style = (Style)FindResource("ToggleSwitchCheckBoxStyle"),
                Content = "Treat as OLED",
                IsChecked = _orchestrator.Settings.IsDisplayOled(d),
                VerticalAlignment = VerticalAlignment.Center
            };
            string id = d.HardwareId;
            oledToggle.Checked += (_, _) =>
            {
                _orchestrator.Settings.GetOrCreatePreference(id).IsOledProtected = true;
                _orchestrator.SaveSettings();
                RefreshDisplayCombos();
            };
            oledToggle.Unchecked += (_, _) =>
            {
                _orchestrator.Settings.GetOrCreatePreference(id).IsOledProtected = false;
                _orchestrator.SaveSettings();
                RefreshDisplayCombos();
            };

            Grid.SetColumn(oledToggle, 1);
            topGrid.Children.Add(info);
            topGrid.Children.Add(oledToggle);
            stack.Children.Add(topGrid);

            // Brightness row
            var brightnessPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            if (d.HardwareBrightnessSupported && d.CurrentHardwareBrightness.HasValue)
            {
                brightnessPanel.Children.Add(new TextBlock
                {
                    Text = $"Live Hardware Brightness: {d.CurrentHardwareBrightness.Value}%",
                    Foreground = (Brush)FindResource("OledAccentBrush"),
                    FontWeight = FontWeights.Medium
                });
            }
            else
            {
                int nominal = _orchestrator.Settings.GetNominalBrightness(d);
                var label = new TextBlock
                {
                    Text = $"Nominal Brightness (for wear estimate): {nominal}%",
                    Foreground = (Brush)FindResource("OledTextSecondaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Width = 280
                };
                var slider = new Slider
                {
                    Style = (Style)FindResource("OledSliderStyle"),
                    Width = 200,
                    Minimum = 10,
                    Maximum = 100,
                    TickFrequency = 5,
                    IsSnapToTickEnabled = true,
                    Value = nominal
                };
                slider.ValueChanged += (_, args) =>
                {
                    int val = (int)Math.Round(args.NewValue);
                    label.Text = $"Nominal Brightness (for wear estimate): {val}%";
                    _orchestrator.Settings.GetOrCreatePreference(id).NominalBrightnessPercent = val;
                    _orchestrator.SaveSettings();
                };
                brightnessPanel.Children.Add(label);
                brightnessPanel.Children.Add(slider);
            }
            stack.Children.Add(brightnessPanel);

            card.Child = stack;
            DisplaysConfigPanel.Children.Add(card);
        }
    }

    private void RefreshDisplayCombos()
    {
        string? prevUsageId = (UsageDisplayCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        string? prevMaintId = (MaintenanceDisplayCombo.SelectedItem as ComboBoxItem)?.Tag as string;

        UsageDisplayCombo.Items.Clear();
        MaintenanceDisplayCombo.Items.Clear();

        foreach (var d in _orchestrator.Displays)
        {
            string label = _orchestrator.Settings.IsDisplayOled(d)
                ? $"{d.DisplayTitle} (OLED · {d.Bounds.Width}x{d.Bounds.Height})"
                : $"{d.DisplayTitle} ({d.Bounds.Width}x{d.Bounds.Height})";

            UsageDisplayCombo.Items.Add(new ComboBoxItem { Content = label, Tag = d.HardwareId });
            MaintenanceDisplayCombo.Items.Add(new ComboBoxItem { Content = label, Tag = d.HardwareId });
        }

        if (UsageDisplayCombo.Items.Count > 0)
        {
            if (prevUsageId is null || !SelectComboByTag(UsageDisplayCombo, prevUsageId))
            {
                UsageDisplayCombo.SelectedIndex = 0;
            }
        }

        if (MaintenanceDisplayCombo.Items.Count > 0)
        {
            if (prevMaintId is null || !SelectComboByTag(MaintenanceDisplayCombo, prevMaintId))
            {
                MaintenanceDisplayCombo.SelectedIndex = 0;
            }
        }
    }

    private void RefreshStaticUiPage()
    {
        bool prev = _isBindingUi;
        _isBindingUi = true;
        try
        {
            var snap = _staticUiGuard.LoadSnapshot();
            if (snap is not null)
            {
                SnapshotStatusTitle.Text = "Original Windows Snapshot Saved";
                SnapshotStatusText.Text = $"Captured {snap.CapturedUtc.ToLocalTime():yyyy-MM-dd HH:mm}. Click Restore anytime to revert all Static-UI changes.";
                RestoreWindowsButton.IsEnabled = true;
            }
            else
            {
                SnapshotStatusTitle.Text = "No Snapshot Needed Yet";
                SnapshotStatusText.Text = "A backup snapshot will be captured once before your first toggle below.";
                RestoreWindowsButton.IsEnabled = false;
            }

            TaskbarAutoHideToggle.IsChecked = _staticUiGuard.IsTaskbarAutoHideEnabled();
            HideDesktopIconsToggle.IsChecked = _staticUiGuard.AreDesktopIconsHidden();
            BlackWallpaperToggle.IsChecked = _staticUiGuard.IsBlackWallpaperActive();
            DarkModeToggle.IsChecked = _staticUiGuard.IsDarkModeEnabled();
        }
        finally
        {
            _isBindingUi = prev;
        }
    }

    private void RefreshSmartPausePage()
    {
        RefreshWhitelistBox();
        UpdateManualPauseStatusText();
    }

    private void RefreshWhitelistBox()
    {
        WhitelistListBox.Items.Clear();
        foreach (string item in _orchestrator.Settings.ProcessWhitelist.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            WhitelistListBox.Items.Add(item);
        }
    }

    private void RefreshRunningApps()
    {
        RunningAppsCombo.Items.Clear();
        foreach (string name in _systemService.GetVisibleWindowProcessNames())
        {
            RunningAppsCombo.Items.Add(name);
        }
        if (RunningAppsCombo.Items.Count > 0)
        {
            RunningAppsCombo.SelectedIndex = 0;
        }
    }

    private void UpdateManualPauseStatusText()
    {
        if (_orchestrator.IsPausedUntilRestart)
        {
            ManualPauseStatusText.Text = "Status: Paused until OledCare restarts.";
        }
        else if (_orchestrator.IsPausedManually && _orchestrator.ManualPauseUntilUtc.HasValue)
        {
            ManualPauseStatusText.Text = $"Status: Paused until {_orchestrator.ManualPauseUntilUtc.Value.ToLocalTime():HH:mm:ss}.";
        }
        else
        {
            ManualPauseStatusText.Text = "Status: Not manually paused.";
        }
    }

    private void RefreshUsagePage()
    {
        string? selectedId = (UsageDisplayCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrWhiteSpace(selectedId))
        {
            return;
        }

        var record = _orchestrator.UsageStats.Displays.GetValueOrDefault(selectedId);
        if (record is null)
        {
            return;
        }

        MetricCycleHours.Text = $"{record.CurrentCycleActiveMinutes / 60.0:0.00} h";
        MetricCycleSubtitle.Text = $"Threshold: {_orchestrator.Settings.RestReminderHours:0.0} h";
        MetricTotalActive.Text = $"{record.TotalActiveMinutes / 60.0:0.00} h";
        MetricTotalEffective.Text = $"{record.TotalEffectiveWearMinutes / 60.0:0.00} h";

        var days = record.GetLastNDays(7, DateTime.Now);
        double maxMinutes = Math.Max(30.0, days.Max(d => Math.Max(d.ActiveMinutes, d.EffectiveWearMinutes)));

        UsageChartGrid.Children.Clear();
        UsageChartGrid.ColumnDefinitions.Clear();
        for (int i = 0; i < days.Count; i++)
        {
            UsageChartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var entry = days[i];
            var colStack = new Grid { Margin = new Thickness(6, 0, 6, 0) };
            colStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            colStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var barsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom
            };

            double activeHeight = Math.Max(entry.ActiveMinutes > 0.1 ? 4 : 1, (entry.ActiveMinutes / maxMinutes) * 140.0);
            double effectiveHeight = Math.Max(entry.EffectiveWearMinutes > 0.1 ? 4 : 1, (entry.EffectiveWearMinutes / maxMinutes) * 140.0);

            barsPanel.Children.Add(new Rectangle
            {
                Width = 16,
                Height = activeHeight,
                Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129)),
                RadiusX = 3,
                RadiusY = 3,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = $"Active: {entry.ActiveMinutes:0.0} min"
            });

            barsPanel.Children.Add(new Rectangle
            {
                Width = 16,
                Height = effectiveHeight,
                Fill = new SolidColorBrush(Color.FromRgb(245, 158, 11)),
                RadiusX = 3,
                RadiusY = 3,
                ToolTip = $"Effective wear: {entry.EffectiveWearMinutes:0.0} min"
            });

            string labelText = DateTime.TryParse(entry.DateKey, out var dt) ? dt.ToString("ddd") : entry.DateKey;
            var label = new TextBlock
            {
                Text = labelText,
                FontSize = 11,
                Foreground = (Brush)FindResource("OledTextSecondaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            };

            Grid.SetRow(barsPanel, 0);
            Grid.SetRow(label, 1);
            colStack.Children.Add(barsPanel);
            colStack.Children.Add(label);
            Grid.SetColumn(colStack, i);
            UsageChartGrid.Children.Add(colStack);
        }
    }

    // Event handlers
    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _orchestrator.Settings.ProtectionEnabled = MasterProtectionToggle.IsChecked == true;
        _orchestrator.SaveSettings();
        RefreshDashboard();
    }

    private void OnBlackoutNowClick(object sender, RoutedEventArgs e) => _orchestrator.ManualBlackoutNow();
    private void OnPause30Click(object sender, RoutedEventArgs e) => _orchestrator.PauseFor(TimeSpan.FromMinutes(30));
    private void OnPause60Click(object sender, RoutedEventArgs e) => _orchestrator.PauseFor(TimeSpan.FromHours(1));
    private void OnPauseRestartClick(object sender, RoutedEventArgs e) => _orchestrator.PauseFor(null);
    private void OnResumeClick(object sender, RoutedEventArgs e) => _orchestrator.ResumeProtection();
    private void OnRestDisplayClick(object sender, RoutedEventArgs e) => _orchestrator.RestDisplayNow();
    private void OnEmergencyResetClick(object sender, RoutedEventArgs e) => _app.TriggerEmergencyReset();

    private void OnRefreshDisplaysClick(object sender, RoutedEventArgs e)
    {
        _orchestrator.RefreshDisplays();
        RefreshDisplayCombos();
        RefreshDisplaysPage();
        RefreshDashboard();
    }

    private void OnProtectionSettingChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        var s = _orchestrator.Settings;
        s.IndependentPerDisplayIdle = IndependentIdleToggle.IsChecked == true;
        s.AcProfile.HardwareBacklightDimEnabled = AcHwDimToggle.IsChecked == true;
        s.BatteryProfile.HardwareBacklightDimEnabled = BatHwDimToggle.IsChecked == true;
        s.FocusDimEnabled = FocusDimToggle.IsChecked == true;
        s.SaveSettingsSafe(_orchestrator);
    }

    private void OnPixelShiftToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        bool enabled = PixelShiftToggle.IsChecked == true;
        _orchestrator.Settings.PixelShiftEnabled = enabled;
        if (!enabled)
        {
            _orchestrator.NotifyPixelShiftDisabled();
        }
        _orchestrator.SaveSettings();
        PixelShiftTrackedText.Text = $"{_orchestrator.TrackedPixelShiftWindows} window(s) currently tracked";
    }

    private void OnProtectionComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        if (ScreensaverModeCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<ScreensaverMode>(item.Tag?.ToString(), out var mode))
        {
            _orchestrator.Settings.ScreensaverMode = mode;
            _orchestrator.SaveSettings();
        }
    }

    private void OnProtectionSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _isBindingUi) return;
        var s = _orchestrator.Settings;

        s.MouseJitterDeadzonePx = (int)Math.Round(DeadzoneSlider.Value);
        DeadzoneValueText.Text = $"{s.MouseJitterDeadzonePx} px";

        s.AcProfile.DimDelaySeconds = (int)Math.Round(AcDimDelaySlider.Value);
        AcDimDelayText.Text = $"{s.AcProfile.DimDelaySeconds}s";
        s.AcProfile.BlackoutDelaySeconds = (int)Math.Round(AcBlackoutDelaySlider.Value);
        AcBlackoutDelayText.Text = $"{s.AcProfile.BlackoutDelaySeconds}s";
        s.AcProfile.DimOpacity = Math.Round(AcDimOpacitySlider.Value) / 100.0;
        AcDimOpacityText.Text = $"{Math.Round(AcDimOpacitySlider.Value):0}%";
        s.AcProfile.HardwareBacklightDimPercent = (int)Math.Round(AcHwDimPercentSlider.Value);
        AcHwDimPercentText.Text = $"{s.AcProfile.HardwareBacklightDimPercent}%";

        s.BatteryProfile.DimDelaySeconds = (int)Math.Round(BatDimDelaySlider.Value);
        BatDimDelayText.Text = $"{s.BatteryProfile.DimDelaySeconds}s";
        s.BatteryProfile.BlackoutDelaySeconds = (int)Math.Round(BatBlackoutDelaySlider.Value);
        BatBlackoutDelayText.Text = $"{s.BatteryProfile.BlackoutDelaySeconds}s";
        s.BatteryProfile.DimOpacity = Math.Round(BatDimOpacitySlider.Value) / 100.0;
        BatDimOpacityText.Text = $"{Math.Round(BatDimOpacitySlider.Value):0}%";
        s.BatteryProfile.HardwareBacklightDimPercent = (int)Math.Round(BatHwDimPercentSlider.Value);
        BatHwDimPercentText.Text = $"{s.BatteryProfile.HardwareBacklightDimPercent}%";

        s.FocusDimOpacity = Math.Round(FocusDimOpacitySlider.Value) / 100.0;
        FocusDimOpacityText.Text = $"{Math.Round(FocusDimOpacitySlider.Value):0}%";

        s.PixelShiftRadiusPx = (int)Math.Round(PixelShiftRadiusSlider.Value);
        PixelShiftRadiusText.Text = $"{s.PixelShiftRadiusPx} px";
        s.PixelShiftIntervalSeconds = (int)Math.Round(PixelShiftIntervalSlider.Value);
        PixelShiftIntervalText.Text = $"{s.PixelShiftIntervalSeconds}s";
        s.PixelShiftIdleThresholdSeconds = (int)Math.Round(PixelShiftIdleSlider.Value);
        PixelShiftIdleText.Text = $"{s.PixelShiftIdleThresholdSeconds}s";

        _orchestrator.SaveSettings();
    }

    private void OnRestorePixelShiftClick(object sender, RoutedEventArgs e)
    {
        int restored = _orchestrator.RestorePixelShiftedWindows();
        PixelShiftTrackedText.Text = $"Restored {restored} window(s). 0 currently tracked.";
    }

    private void OnRefreshStaticUiClick(object sender, RoutedEventArgs e) => RefreshStaticUiPage();

    private void OnTaskbarAutoHideChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _staticUiGuard.SetTaskbarAutoHide(TaskbarAutoHideToggle.IsChecked == true);
        RefreshStaticUiPage();
    }

    private void OnHideDesktopIconsChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _staticUiGuard.SetDesktopIconsHidden(HideDesktopIconsToggle.IsChecked == true);
        RefreshStaticUiPage();
    }

    private void OnBlackWallpaperChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _staticUiGuard.SetBlackWallpaper(BlackWallpaperToggle.IsChecked == true);
        RefreshStaticUiPage();
    }

    private void OnDarkModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _staticUiGuard.SetDarkMode(DarkModeToggle.IsChecked == true);
        RefreshStaticUiPage();
    }

    private void OnRestoreWindowsStateClick(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = _staticUiGuard.RestoreOriginalWindowsState();
        _orchestrator.AddLog(msg);
        RefreshStaticUiPage();
        if (!ok)
        {
            MessageBox.Show(msg, "OledCare Restore", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnSmartPauseSettingChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _orchestrator.Settings.PauseOnFullscreen = PauseFullscreenToggle.IsChecked == true;
        _orchestrator.Settings.PauseOnMediaOrCall = PauseMediaToggle.IsChecked == true;
        _orchestrator.Settings.GameModeEnabled = GameModeToggle.IsChecked == true;
        _orchestrator.SaveSettings();
    }

    private void OnAddWhitelistClick(object sender, RoutedEventArgs e)
    {
        AddWhitelistEntry(WhitelistInputBox.Text);
        WhitelistInputBox.Clear();
    }

    private void OnRefreshRunningAppsClick(object sender, RoutedEventArgs e) => RefreshRunningApps();

    private void OnAddRunningAppClick(object sender, RoutedEventArgs e)
    {
        if (RunningAppsCombo.SelectedItem is string name)
        {
            AddWhitelistEntry(name);
        }
    }

    private void AddWhitelistEntry(string raw)
    {
        string normalized = ProcessWhitelistMatcher.Normalize(raw);
        if (string.IsNullOrEmpty(normalized))
        {
            return;
        }

        if (!_orchestrator.Settings.ProcessWhitelist.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            _orchestrator.Settings.ProcessWhitelist.Add(normalized);
            _orchestrator.SaveSettings();
            RefreshWhitelistBox();
        }
    }

    private void OnRemoveWhitelistClick(object sender, RoutedEventArgs e)
    {
        if (WhitelistListBox.SelectedItem is string selected)
        {
            _orchestrator.Settings.ProcessWhitelist.RemoveAll(x => string.Equals(x, selected, StringComparison.OrdinalIgnoreCase));
            _orchestrator.SaveSettings();
            RefreshWhitelistBox();
        }
    }

    private void OnUsageDisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        RefreshUsagePage();
    }

    private void OnUsageSettingChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _orchestrator.Settings.RestReminderEnabled = RestReminderToggle.IsChecked == true;
        _orchestrator.SaveSettings();
    }

    private void OnUsageSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _orchestrator.Settings.RestReminderHours = Math.Round(RestHoursSlider.Value * 2.0) / 2.0;
        _orchestrator.Settings.RestAutoResetMinutes = (int)Math.Round(RestResetMinutesSlider.Value);
        RestHoursText.Text = $"{_orchestrator.Settings.RestReminderHours:0.0} h";
        RestResetMinutesText.Text = $"{_orchestrator.Settings.RestAutoResetMinutes} min";
        _orchestrator.SaveSettings();
        RefreshUsagePage();
    }

    private void OnMarkRestedClick(object sender, RoutedEventArgs e)
    {
        if ((UsageDisplayCombo.SelectedItem as ComboBoxItem)?.Tag is string id)
        {
            _orchestrator.MarkDisplayRested(id);
            RefreshUsagePage();
        }
    }

    private void OnSnoozeRestClick(object sender, RoutedEventArgs e)
    {
        if ((UsageDisplayCombo.SelectedItem as ComboBoxItem)?.Tag is string id)
        {
            _orchestrator.SnoozeRestReminder(id, TimeSpan.FromMinutes(30));
            RefreshUsagePage();
        }
    }

    private void OnSweepAckChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        LaunchSweepButton.IsEnabled = SweepAcknowledgeCheck.IsChecked == true;
    }

    private void OnLaunchSweepClick(object sender, RoutedEventArgs e)
    {
        DisplayInfo? target = GetSelectedMaintenanceDisplay();
        if (target is null) return;

        SweepPattern pattern = SweepPattern.ScrollingColorBars;
        if (SweepPatternCombo.SelectedItem is ComboBoxItem pItem &&
            Enum.TryParse<SweepPattern>(pItem.Tag?.ToString(), out var parsed))
        {
            pattern = parsed;
        }

        int minutes = 3;
        if (SweepDurationCombo.SelectedItem is ComboBoxItem dItem &&
            int.TryParse(dItem.Tag?.ToString(), out int parsedMin))
        {
            minutes = parsedMin;
        }

        var sweep = new MaintenanceSweepWindow(target, pattern, TimeSpan.FromMinutes(minutes));
        _app.RegisterUtilityWindow(sweep);
        sweep.Show();
    }

    private void OnLaunchUniformityClick(object sender, RoutedEventArgs e)
    {
        DisplayInfo? target = GetSelectedMaintenanceDisplay();
        if (target is null) return;

        var inspector = new UniformityTestWindow(target);
        _app.RegisterUtilityWindow(inspector);
        inspector.Show();
    }

    private DisplayInfo? GetSelectedMaintenanceDisplay()
    {
        string? id = (MaintenanceDisplayCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        return _orchestrator.Displays.FirstOrDefault(d => string.Equals(d.HardwareId, id, StringComparison.OrdinalIgnoreCase))
               ?? _orchestrator.Displays.FirstOrDefault();
    }

    private void OnStartWithWindowsChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        bool enable = StartWithWindowsToggle.IsChecked == true;
        var (ok, msg) = _startupService.SetEnabled(enable);
        _orchestrator.Settings.StartWithWindows = ok && enable;
        _orchestrator.SaveSettings();
        _orchestrator.AddLog(msg);
        if (!ok)
        {
            MessageBox.Show(msg, "OledCare Startup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnAppSettingChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;
        _orchestrator.Settings.MinimizeToTrayOnClose = MinimizeToTrayToggle.IsChecked == true;
        _orchestrator.Settings.ExcludeOverlaysFromCapture = ExcludeCaptureToggle.IsChecked == true;
        _orchestrator.SaveSettings();
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        string dir = JsonFileStore.DefaultDataDirectory;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            "Reset all OledCare settings back to defaults? Your usage history and Windows snapshot will be kept.",
            "Reset OledCare Defaults",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _orchestrator.ResetSettingsToDefault();
            BindAllControls();
            RefreshDisplaysPage();
            RefreshDashboard();
        }
    }

    private void OnExitAppClick(object sender, RoutedEventArgs e) => _app.ExitApplication();

    // Helpers
    private Border CreateCardBorder() => new() { Style = (Style)FindResource("CardBorderStyle") };

    private static Border CreatePill(string text, string bgHex, string fgHex) => new()
    {
        Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex)),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(8, 2, 8, 2),
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex))
        }
    };

    private static bool SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (object item in combo.Items)
        {
            if (item is ComboBoxItem cbi && string.Equals(cbi.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return true;
            }
        }
        return false;
    }
}

internal static class SettingsSaveExtensions
{
    public static void SaveSettingsSafe(this AppSettings _, ProtectionOrchestrator orchestrator) =>
        orchestrator.SaveSettings();
}
