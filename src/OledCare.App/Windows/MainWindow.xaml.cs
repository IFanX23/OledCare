using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using OledCare.App.Interop;
using OledCare.App.Services;
using OledCare.Core.Logic;
using OledCare.Core.Models;
using OledCare.Core.Storage;

namespace OledCare.App.Windows;

public partial class MainWindow : Window
{
    private sealed class DashboardDisplayCardView
    {
        public required Border OledPill { get; init; }
        public required TextBlock OledPillText { get; init; }
        public required TextBlock StageText { get; init; }
        public required TextBlock CycleText { get; init; }
    }

    private sealed class UsageBarColumnView
    {
        public required Rectangle ActiveBar { get; init; }
        public required Rectangle EffectiveBar { get; init; }
        public required TextBlock DayLabel { get; init; }
        public string LastActiveTooltip { get; set; } = string.Empty;
        public string LastEffectiveTooltip { get; set; } = string.Empty;
    }

    private sealed class ThemeCardView
    {
        public required AppColorTheme ThemeId { get; init; }
        public required Button CardButton { get; init; }
        public required FrameworkElement ActiveBadge { get; init; }
    }

    private static readonly FontFamily ConsolasFont = new("Consolas");

    private readonly App _app;
    private readonly ProtectionOrchestrator _orchestrator;
    private readonly StaticUiGuardService _staticUiGuard;
    private readonly StartupService _startupService;
    private readonly SystemActivityService _systemService;
    private readonly DispatcherTimer _settingsSaveDebounceTimer;

    private readonly List<string> _dashboardDisplayKeys = [];
    private readonly Dictionary<string, DashboardDisplayCardView> _dashboardCards =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<UsageBarColumnView> _usageBarViews = [];
    private readonly List<ThemeCardView> _themeCardViews = [];

    private int _lastRenderedLogCount = -1;
    private ActivityLogEntry? _lastRenderedTopLog;
    private bool _isUiReady;
    private bool _isBindingUi;
    private DateTime _lastDashboardRefreshUtc = DateTime.MinValue;
    private string _activePage = "Dashboard";
    private StartupRegistrationState _lastStartupState = StartupRegistrationState.Disabled;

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

        _settingsSaveDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(350)
        };
        _settingsSaveDebounceTimer.Tick += (_, _) =>
        {
            _settingsSaveDebounceTimer.Stop();
            _orchestrator.SaveSettings();
        };

        SourceInitialized += (_, _) =>
        {
            ApplyTitleBarTheme(ThemeManager.GetPalette(_orchestrator.Settings.ColorTheme));
        };

        Closing += OnWindowClosing;
        _orchestrator.StateUpdated += OnOrchestratorStateUpdated;

        BuildThemePickerCards();
        BrandLogoIcon.ApplyThemePalette(ThemeManager.GetPalette(_orchestrator.Settings.ColorTheme));
        BindAllControls();
        RefreshDisplayCombos();
        RefreshDashboard();
        RefreshDisplaysPage();
        RefreshStaticUiPage();
        RefreshRunningApps();
        _isUiReady = true;
    }

    public void ApplyTheme(AppThemePalette palette)
    {
        ApplyTitleBarTheme(palette);
        BrandLogoIcon.ApplyThemePalette(palette);
    }

    public void ApplyTitleBarTheme(AppThemePalette palette)
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != 0)
        {
            NativeMethods.ApplyTitleBarTheme(hwnd, palette.IsDark, palette.Bg.R, palette.Bg.G, palette.Bg.B);
        }
    }

    private void RequestDebouncedSettingsSave()
    {
        _settingsSaveDebounceTimer.Stop();
        _settingsSaveDebounceTimer.Start();
    }

    private void FlushPendingSettingsSave()
    {
        if (_settingsSaveDebounceTimer.IsEnabled)
        {
            _settingsSaveDebounceTimer.Stop();
            _orchestrator.SaveSettings();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        FlushPendingSettingsSave();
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
            case "Settings":
                BindSettingsPage();
                _app.SyncTrayStartupState();
                break;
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
            BrandLogoIcon.IsProtectionActive = _orchestrator.IsProtectionActive;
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
            UpdateProfileDelayHint(s.AcProfile, AcDelayHintText);
            UpdateProfileDelayHint(s.BatteryProfile, BatDelayHintText);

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

    public void RefreshStartupUi()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshStartupUi);
            return;
        }

        BindStartupControls();
        UpdateStartupOnboardingBanner();
    }

    private void BindSettingsPage()
    {
        bool prev = _isBindingUi;
        _isBindingUi = true;
        try
        {
            var s = _orchestrator.Settings;
            BindStartupControlsCore();
            MinimizeToTrayToggle.IsChecked = s.MinimizeToTrayOnClose;
            ExcludeCaptureToggle.IsChecked = s.ExcludeOverlaysFromCapture;
            HotkeyStatusText.Text = _app.IsHotkeyRegistered
                ? "Global Emergency Hotkey (Ctrl+Alt+Shift+O): Active"
                : "Global Emergency Hotkey (Ctrl+Alt+Shift+O): Unavailable (in use by another app)";
            HotkeyStatusText.SetResourceReference(TextBlock.ForegroundProperty, _app.IsHotkeyRegistered ? "OledAccentBrush" : "OledWarningBrush");
            UpdateThemeCardSelection();
        }
        finally
        {
            _isBindingUi = prev;
        }
    }

    private void BindStartupControls()
    {
        bool prev = _isBindingUi;
        _isBindingUi = true;
        try
        {
            BindStartupControlsCore();
        }
        finally
        {
            _isBindingUi = prev;
        }
    }

    private void BindStartupControlsCore()
    {
        var s = _orchestrator.Settings;
        StartupStatus status = _app.GetStartupStatus();
        _lastStartupState = status.State;

        StartWithWindowsToggle.IsChecked = status.IsEffectivelyEnabled;
        SelectComboByTag(StartupLaunchModeCombo, s.StartMinimizedWithWindows ? "Minimized" : "Dashboard");
        SelectNearestDelayCombo(StartupDelayCombo, s.StartupDelaySeconds);
        ShowStartupNotificationToggle.IsChecked = s.ShowStartupNotification;

        (string badgeBg, string badgeFg) = status.State switch
        {
            StartupRegistrationState.Active or StartupRegistrationState.OptionsOutOfSync =>
                ("OledAccentDimBrush", "OledAccentBrush"),
            StartupRegistrationState.DisabledByWindows or StartupRegistrationState.PathMismatch =>
                ("OledWarningBgBrush", "OledWarningTextBrush"),
            StartupRegistrationState.Unavailable =>
                ("OledDangerBgBrush", "OledDangerButtonFgBrush"),
            _ =>
                ("OledPillNeutralBgBrush", "OledPillNeutralFgBrush")
        };
        StartupStatusBadge.SetResourceReference(Border.BackgroundProperty, badgeBg);
        StartupStatusBadgeText.SetResourceReference(TextBlock.ForegroundProperty, badgeFg);
        StartupStatusBadgeText.Text = status.Summary;

        if (status.State is StartupRegistrationState.DisabledByWindows
            or StartupRegistrationState.PathMismatch
            or StartupRegistrationState.Unavailable)
        {
            StartupDiagnosticBanner.Visibility = Visibility.Visible;
            StartupDiagnosticText.Text = status.Detail;
            if (status.State == StartupRegistrationState.PathMismatch)
            {
                StartupDiagnosticActionButton.Content = "Repair Path";
                StartupDiagnosticActionButton.Visibility = Visibility.Visible;
            }
            else if (status.State == StartupRegistrationState.DisabledByWindows)
            {
                StartupDiagnosticActionButton.Content = "Re-enable";
                StartupDiagnosticActionButton.Visibility = Visibility.Visible;
            }
            else
            {
                StartupDiagnosticActionButton.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            StartupDiagnosticBanner.Visibility = Visibility.Collapsed;
        }

        string detailLine = status.HasRegistryEntry
            ? $"HKCU Run: {status.RegisteredCommand}"
            : status.Detail;
        StartupDetailText.Text = detailLine;
        StartupDetailText.ToolTip = status.HasRegistryEntry ? status.RegisteredCommand : status.Detail;
    }

    private void UpdateStartupOnboardingBanner()
    {
        if (StartupOnboardingBanner is null)
        {
            return;
        }

        bool showBanner = !_orchestrator.Settings.StartupPromptDismissed
                          && !_app.GetStartupStatus().HasRegistryEntry;
        StartupOnboardingBanner.Visibility = showBanner ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshDashboard()
    {
        bool prev = _isBindingUi;
        _isBindingUi = true;
        MasterProtectionToggle.IsChecked = _orchestrator.Settings.ProtectionEnabled;
        _isBindingUi = prev;

        UpdateStartupOnboardingBanner();

        var pwr = _orchestrator.PowerStatus;
        PowerBadgeText.Text = pwr.IsOnBattery ? $"Battery {pwr.BatteryPercent}%" : "AC Power";
        PowerBadgeBorder.SetResourceReference(Border.BackgroundProperty, pwr.IsOnBattery ? "OledWarningBgBrush" : "OledAccentSurfaceBgBrush");
        PowerBadgeBorder.SetResourceReference(Border.BorderBrushProperty, pwr.IsOnBattery ? "OledWarningBorderBrush" : "OledAccentSurfaceBorderBrush");
        PowerBadgeText.SetResourceReference(TextBlock.ForegroundProperty, pwr.IsOnBattery ? "OledWarningBrush" : "OledAccentBrush");

        int oledCount = _orchestrator.Displays.Count(_orchestrator.Settings.IsDisplayOled);
        BrandLogoIcon.IsProtectionActive = _orchestrator.IsProtectionActive;
        if (!_orchestrator.Settings.ProtectionEnabled)
        {
            StatusHeadlineText.Text = "Protection Disabled";
            StatusDetailText.Text = "Toggle Protection on to resume idle dimming and blackout.";
            StatusDot.SetResourceReference(Shape.FillProperty, "OledDangerBrush");
        }
        else if (_orchestrator.IsPausedManually)
        {
            StatusHeadlineText.Text = "Paused Manually";
            StatusDetailText.Text = _orchestrator.IsPausedUntilRestart
                ? "Protection paused until OledCare restarts."
                : $"Paused until {_orchestrator.ManualPauseUntilUtc?.ToLocalTime():HH:mm}.";
            StatusDot.SetResourceReference(Shape.FillProperty, "OledWarningBrush");
        }
        else if (_orchestrator.Settings.GameModeEnabled)
        {
            StatusHeadlineText.Text = "Game Mode Active";
            StatusDetailText.Text = "All idle dimming and blackout overlays are temporarily paused.";
            StatusDot.SetResourceReference(Shape.FillProperty, "OledWarningBrush");
        }
        else
        {
            StatusHeadlineText.Text = oledCount > 0 ? "Protection Active" : "No Displays Marked OLED";
            StatusDetailText.Text = oledCount > 0
                ? $"Actively protecting {oledCount} of {_orchestrator.Displays.Count} display(s)."
                : "Open Displays to toggle which monitor(s) should receive OLED protection.";
            StatusDot.SetResourceReference(Shape.FillProperty, oledCount > 0 ? "OledAccentBrush" : "OledWarningBrush");
        }

        var displays = _orchestrator.Displays;
        var currentKeys = displays
            .Select(d => $"{d.HardwareId}|{d.IsPrimary}|{d.DisplayTitle}|{d.ResolutionSummary}|{d.OutputTechnology}|{d.EdidManufacturer}|{d.Bounds}")
            .ToList();

        if (!currentKeys.SequenceEqual(_dashboardDisplayKeys, StringComparer.Ordinal))
        {
            _dashboardDisplayKeys.Clear();
            _dashboardDisplayKeys.AddRange(currentKeys);
            _dashboardCards.Clear();
            DashboardDisplaysPanel.Children.Clear();

            foreach (var d in displays)
            {
                bool isOled = _orchestrator.Settings.IsDisplayOled(d);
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

                var oledPill = CreatePill(
                    isOled ? "OLED" : "Standard",
                    isOled ? "OledAccentDimBrush" : "OledPillNeutralBgBrush",
                    isOled ? "OledAccentBrush" : "OledPillNeutralFgBrush");
                titleRow.Children.Add(oledPill);

                if (d.IsPrimary)
                {
                    titleRow.Children.Add(CreatePill("Primary", "OledPillInfoBgBrush", "OledPillInfoFgBrush"));
                }
                left.Children.Add(titleRow);

                left.Children.Add(new TextBlock
                {
                    Text = $"{d.ResolutionSummary} · {d.OutputTechnology} · EDID {d.EdidManufacturer} · {d.Bounds}",
                    Style = (Style)FindResource("MutedTextStyle"),
                    Margin = new Thickness(0, 4, 0, 0)
                });

                var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var stageTextBlock = new TextBlock
                {
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                var cycleTextBlock = new TextBlock
                {
                    Style = (Style)FindResource("MutedTextStyle"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                right.Children.Add(stageTextBlock);
                right.Children.Add(cycleTextBlock);

                Grid.SetColumn(right, 1);
                grid.Children.Add(left);
                grid.Children.Add(right);
                card.Child = grid;
                DashboardDisplaysPanel.Children.Add(card);

                _dashboardCards[d.HardwareId] = new DashboardDisplayCardView
                {
                    OledPill = oledPill,
                    OledPillText = (TextBlock)oledPill.Child,
                    StageText = stageTextBlock,
                    CycleText = cycleTextBlock
                };
            }
        }

        foreach (var d in displays)
        {
            if (!_dashboardCards.TryGetValue(d.HardwareId, out var view))
            {
                continue;
            }

            bool isOled = _orchestrator.Settings.IsDisplayOled(d);
            var st = _orchestrator.GetRuntimeState(d.HardwareId);
            var usage = _orchestrator.UsageStats.GetOrCreate(d.HardwareId, d.DisplayTitle);

            view.OledPill.SetResourceReference(Border.BackgroundProperty, isOled ? "OledAccentDimBrush" : "OledPillNeutralBgBrush");
            view.OledPillText.Text = isOled ? "OLED" : "Standard";
            view.OledPillText.SetResourceReference(TextBlock.ForegroundProperty, isOled ? "OledAccentBrush" : "OledPillNeutralFgBrush");

            view.StageText.Text = !isOled
                ? "Unprotected"
                : st.PauseReason != PauseReason.None
                    ? $"Paused ({st.PauseDetail})"
                    : $"{st.Stage} · Idle {st.IdleSeconds:0}s";
            view.StageText.SetResourceReference(
                TextBlock.ForegroundProperty,
                st.Stage == IdleStage.Blackout
                    ? "OledAccentBrush"
                    : st.PauseReason != PauseReason.None
                        ? "OledWarningBrush"
                        : "OledTextPrimaryBrush");

            view.CycleText.Text = $"Cycle: {usage.CurrentCycleActiveMinutes / 60.0:0.00}h" + (st.RestReminderDue ? " (Rest Due)" : "");
        }

        var topLog = _orchestrator.RecentLog.Count > 0 ? _orchestrator.RecentLog[0] : null;
        if (_orchestrator.RecentLog.Count != _lastRenderedLogCount || !Equals(topLog, _lastRenderedTopLog))
        {
            _lastRenderedLogCount = _orchestrator.RecentLog.Count;
            _lastRenderedTopLog = topLog;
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
                    var timeText = new TextBlock
                    {
                        Text = entry.TimestampLocal.ToString("HH:mm:ss"),
                        FontFamily = ConsolasFont,
                        FontSize = 11.5,
                        Width = 72
                    };
                    timeText.SetResourceReference(TextBlock.ForegroundProperty, "OledTextMutedBrush");
                    row.Children.Add(timeText);

                    var msgText = new TextBlock
                    {
                        Text = entry.Message,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    msgText.SetResourceReference(TextBlock.ForegroundProperty, "OledTextSecondaryBrush");
                    row.Children.Add(msgText);
                    ActivityLogPanel.Children.Add(row);
                }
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
            if (d.IsInternal) titleRow.Children.Add(CreatePill("Internal Panel", "OledAccentDimBrush", "OledAccentSoftTextBrush"));
            if (d.LikelyOled) titleRow.Children.Add(CreatePill("Likely OLED", "OledPillHighlightBgBrush", "OledPillHighlightFgBrush"));
            info.Children.Add(titleRow);

            info.Children.Add(new TextBlock
            {
                Text = $"{d.DeviceName} · {d.ResolutionSummary} · DPI {Math.Round(d.DpiScale * 100)}% · {d.OutputTechnology}",
                Style = (Style)FindResource("MutedTextStyle"),
                Margin = new Thickness(0, 4, 0, 0)
            });
            var edidText = new TextBlock
            {
                Text = $"EDID: {d.EdidManufacturer} / 0x{d.EdidProductCode:X4} · Bounds: {d.Bounds} · WorkArea: {d.WorkArea}",
                FontFamily = ConsolasFont,
                FontSize = 11.5,
                Margin = new Thickness(0, 3, 0, 0)
            };
            edidText.SetResourceReference(TextBlock.ForegroundProperty, "OledTextMutedBrush");
            info.Children.Add(edidText);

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
                var brightnessText = new TextBlock
                {
                    Text = $"Live Hardware Brightness: {d.CurrentHardwareBrightness.Value}%",
                    FontWeight = FontWeights.Medium
                };
                brightnessText.SetResourceReference(TextBlock.ForegroundProperty, "OledAccentBrush");
                brightnessPanel.Children.Add(brightnessText);
            }
            else
            {
                int nominal = _orchestrator.Settings.GetNominalBrightness(d);
                var label = new TextBlock
                {
                    Text = $"Nominal Brightness (for wear estimate): {nominal}%",
                    VerticalAlignment = VerticalAlignment.Center,
                    Width = 280
                };
                label.SetResourceReference(TextBlock.ForegroundProperty, "OledTextSecondaryBrush");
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
                    RequestDebouncedSettingsSave();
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

        if (_usageBarViews.Count != days.Count)
        {
            _usageBarViews.Clear();
            UsageChartGrid.Children.Clear();
            UsageChartGrid.ColumnDefinitions.Clear();

            for (int i = 0; i < days.Count; i++)
            {
                UsageChartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var colStack = new Grid { Margin = new Thickness(6, 0, 6, 0) };
                colStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                colStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var barsPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom
                };

                var activeBar = new Rectangle
                {
                    Width = 16,
                    RadiusX = 3,
                    RadiusY = 3,
                    Margin = new Thickness(0, 0, 4, 0)
                };
                activeBar.SetResourceReference(Shape.FillProperty, "OledAccentBrush");

                var effectiveBar = new Rectangle
                {
                    Width = 16,
                    RadiusX = 3,
                    RadiusY = 3
                };
                effectiveBar.SetResourceReference(Shape.FillProperty, "OledWarningBrush");

                barsPanel.Children.Add(activeBar);
                barsPanel.Children.Add(effectiveBar);

                var label = new TextBlock
                {
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 0)
                };
                label.SetResourceReference(TextBlock.ForegroundProperty, "OledTextSecondaryBrush");

                Grid.SetRow(barsPanel, 0);
                Grid.SetRow(label, 1);
                colStack.Children.Add(barsPanel);
                colStack.Children.Add(label);
                Grid.SetColumn(colStack, i);
                UsageChartGrid.Children.Add(colStack);

                _usageBarViews.Add(new UsageBarColumnView
                {
                    ActiveBar = activeBar,
                    EffectiveBar = effectiveBar,
                    DayLabel = label
                });
            }
        }

        for (int i = 0; i < days.Count; i++)
        {
            var entry = days[i];
            var view = _usageBarViews[i];

            view.ActiveBar.Height = Math.Max(entry.ActiveMinutes > 0.1 ? 4 : 1, (entry.ActiveMinutes / maxMinutes) * 140.0);
            view.EffectiveBar.Height = Math.Max(entry.EffectiveWearMinutes > 0.1 ? 4 : 1, (entry.EffectiveWearMinutes / maxMinutes) * 140.0);

            string activeTip = $"Active: {entry.ActiveMinutes:0.0} min";
            if (!string.Equals(view.LastActiveTooltip, activeTip, StringComparison.Ordinal))
            {
                view.LastActiveTooltip = activeTip;
                view.ActiveBar.ToolTip = activeTip;
            }

            string effectiveTip = $"Effective wear: {entry.EffectiveWearMinutes:0.0} min";
            if (!string.Equals(view.LastEffectiveTooltip, effectiveTip, StringComparison.Ordinal))
            {
                view.LastEffectiveTooltip = effectiveTip;
                view.EffectiveBar.ToolTip = effectiveTip;
            }

            view.DayLabel.Text = DateTime.TryParse(entry.DateKey, out var dt) ? dt.ToString("ddd") : entry.DateKey;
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
        _orchestrator.SaveSettings();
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

        UpdateProfileDelayHint(s.AcProfile, AcDelayHintText);
        UpdateProfileDelayHint(s.BatteryProfile, BatDelayHintText);
        RequestDebouncedSettingsSave();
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
        var (ok, msg) = _staticUiGuard.SetBlackWallpaper(BlackWallpaperToggle.IsChecked == true);
        _orchestrator.AddLog(msg);
        RefreshStaticUiPage();
        if (!ok)
        {
            MessageBox.Show(msg, "OledCare Wallpaper", MessageBoxButton.OK, MessageBoxImage.Information);
        }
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
        RequestDebouncedSettingsSave();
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
        StartupActionResult result = _app.SetStartWithWindows(enable);
        if (!result.Success)
        {
            RefreshStartupUi();
            MessageBox.Show(result.Message, "OledCare Startup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnStartupOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isBindingUi) return;

        string modeTag = (StartupLaunchModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Minimized";
        bool startMinimized = string.Equals(modeTag, "Minimized", StringComparison.OrdinalIgnoreCase);

        string delayTag = (StartupDelayCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "0";
        int delaySeconds = int.TryParse(delayTag, out int parsedDelay) ? parsedDelay : 0;

        bool showNotification = ShowStartupNotificationToggle.IsChecked == true;
        StartupActionResult result = _app.UpdateStartupLaunchOptions(startMinimized, delaySeconds, showNotification);
        if (!result.Success)
        {
            MessageBox.Show(result.Message, "OledCare Startup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnStartupDiagnosticActionClick(object sender, RoutedEventArgs e)
    {
        StartupActionResult result = _lastStartupState == StartupRegistrationState.PathMismatch
            ? _app.RepairStartupPath()
            : _app.SetStartWithWindows(true);
        if (!result.Success)
        {
            MessageBox.Show(result.Message, "OledCare Startup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnOpenWindowsStartupAppsClick(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = StartupService.OpenWindowsStartupSettings();
        if (!ok)
        {
            MessageBox.Show(msg, "OledCare Startup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnRefreshStartupStatusClick(object sender, RoutedEventArgs e)
    {
        RefreshStartupUi();
        _app.SyncTrayStartupState();
    }

    private void OnOnboardingEnableStartupClick(object sender, RoutedEventArgs e)
    {
        StartupActionResult result = _app.SetStartWithWindows(true);
        if (!result.Success)
        {
            MessageBox.Show(result.Message, "OledCare Startup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnOnboardingCustomizeStartupClick(object sender, RoutedEventArgs e)
    {
        NavSettings.IsChecked = true;
    }

    private void OnOnboardingDismissStartupClick(object sender, RoutedEventArgs e)
    {
        _orchestrator.Settings.StartupPromptDismissed = true;
        _orchestrator.SaveSettings();
        UpdateStartupOnboardingBanner();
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
            _settingsSaveDebounceTimer.Stop();
            _orchestrator.ResetSettingsToDefault();
            _orchestrator.Settings.StartupPromptDismissed = true;
            _orchestrator.SaveSettings();
            _app.ApplyColorTheme(_orchestrator.Settings.ColorTheme);
            if (_app.GetStartupStatus().HasRegistryEntry)
            {
                StartupActionResult startupReset = _app.SetStartWithWindows(false);
                if (!startupReset.Success)
                {
                    MessageBox.Show(startupReset.Message, "OledCare Startup", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            BindAllControls();
            RefreshDisplaysPage();
            RefreshDashboard();
        }
    }

    private void OnExitAppClick(object sender, RoutedEventArgs e)
    {
        FlushPendingSettingsSave();
        _app.ExitApplication();
    }

    // Helpers
    private void BuildThemePickerCards()
    {
        ThemePickerGrid.Children.Clear();
        _themeCardViews.Clear();

        Style cardButtonStyle = (Style)FindResource("ThemeCardButtonStyle");
        foreach (var palette in ThemeManager.AllThemes)
        {
            // Fixed frozen brushes for this card's own preview swatch so every theme shows its true colours.
            var bgBrush = CreateFrozenBrush(palette.Bg);
            var cardBrush = CreateFrozenBrush(palette.Card);
            var borderBrush = CreateFrozenBrush(palette.BorderBright);
            var accentBrush = CreateFrozenBrush(palette.Accent);

            var swatchGrid = new Grid
            {
                Width = 42,
                Height = 28,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            swatchGrid.Children.Add(new Border
            {
                Background = bgBrush,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5)
            });
            swatchGrid.Children.Add(new Border
            {
                Background = cardBrush,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(5, 5, 16, 5)
            });
            swatchGrid.Children.Add(new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = accentBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });

            var nameText = new TextBlock
            {
                Text = palette.DisplayName,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameText.SetResourceReference(TextBlock.ForegroundProperty, "OledTextPrimaryBrush");

            var taglineText = new TextBlock
            {
                Text = palette.Tagline,
                FontSize = 10.5,
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            taglineText.SetResourceReference(TextBlock.ForegroundProperty, "OledTextSecondaryBrush");

            var activeDot = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(6, 0, 0, 0),
                Visibility = Visibility.Collapsed
            };
            activeDot.SetResourceReference(Border.BackgroundProperty, "OledAccentButtonBgBrush");
            var activeText = new TextBlock
            {
                Text = "Active",
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold
            };
            activeText.SetResourceReference(TextBlock.ForegroundProperty, "OledAccentForegroundBrush");
            activeDot.Child = activeText;

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(nameText);
            textStack.Children.Add(taglineText);

            var contentGrid = new Grid();
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(swatchGrid, 0);
            Grid.SetColumn(textStack, 1);
            Grid.SetColumn(activeDot, 2);
            contentGrid.Children.Add(swatchGrid);
            contentGrid.Children.Add(textStack);
            contentGrid.Children.Add(activeDot);

            var selectedPalette = palette;
            var btn = new Button
            {
                Style = cardButtonStyle,
                Margin = new Thickness(0, 0, 8, 8),
                Content = contentGrid,
                ToolTip = $"{palette.DisplayName} — {palette.Tagline}"
            };
            btn.Click += (_, _) =>
            {
                if (_orchestrator.Settings.ColorTheme == selectedPalette.Id)
                {
                    return;
                }

                _orchestrator.Settings.ColorTheme = selectedPalette.Id;
                _app.ApplyColorTheme(selectedPalette.Id);
                _orchestrator.SaveSettings();
                UpdateThemeCardSelection();
                _orchestrator.AddLog($"Colour theme changed to {selectedPalette.DisplayName}.");
            };

            ThemePickerGrid.Children.Add(btn);
            _themeCardViews.Add(new ThemeCardView
            {
                ThemeId = palette.Id,
                CardButton = btn,
                ActiveBadge = activeDot
            });
        }

        UpdateThemeCardSelection();
    }

    private void UpdateThemeCardSelection()
    {
        AppColorTheme activeTheme = _orchestrator.Settings.ColorTheme;
        foreach (var card in _themeCardViews)
        {
            bool isSelected = card.ThemeId == activeTheme;
            card.CardButton.SetResourceReference(Control.BackgroundProperty, isSelected ? "OledAccentSurfaceBgBrush" : "OledInputBgBrush");
            card.CardButton.SetResourceReference(Control.BorderBrushProperty, isSelected ? "OledAccentBrush" : "OledBorderBrush");
            card.CardButton.BorderThickness = new Thickness(isSelected ? 1.5 : 1);
            card.ActiveBadge.Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateProfileDelayHint(PowerProfileSettings profile, TextBlock hintText)
    {
        if (profile.DimDelaySeconds == 0 && profile.BlackoutDelaySeconds == 0)
        {
            hintText.Text = "Idle dim & blackout are both 0s (disabled for this profile).";
            hintText.SetResourceReference(TextBlock.ForegroundProperty, "OledWarningBrush");
            hintText.Visibility = Visibility.Visible;
        }
        else if (profile.DimDelaySeconds == 0)
        {
            hintText.Text = "Dim delay is 0s — display will jump directly to blackout.";
            hintText.SetResourceReference(TextBlock.ForegroundProperty, "OledTextSecondaryBrush");
            hintText.Visibility = Visibility.Visible;
        }
        else if (profile.BlackoutDelaySeconds > 0 && profile.DimDelaySeconds >= profile.BlackoutDelaySeconds)
        {
            hintText.Text = "Dim delay >= Blackout delay — dimming is skipped; display jumps straight to blackout.";
            hintText.SetResourceReference(TextBlock.ForegroundProperty, "OledWarningBrush");
            hintText.Visibility = Visibility.Visible;
        }
        else
        {
            hintText.Visibility = Visibility.Collapsed;
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private Border CreateCardBorder() => new() { Style = (Style)FindResource("CardBorderStyle") };

    private static Border CreatePill(string text, string bgResourceKey, string fgResourceKey)
    {
        var pillText = new TextBlock
        {
            Text = text,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold
        };
        pillText.SetResourceReference(TextBlock.ForegroundProperty, fgResourceKey);

        var pillBorder = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = pillText
        };
        pillBorder.SetResourceReference(Border.BackgroundProperty, bgResourceKey);
        return pillBorder;
    }

    private static void SelectNearestDelayCombo(ComboBox combo, int delaySeconds)
    {
        string exactTag = StartupCommandLogic.ClampDelaySeconds(delaySeconds).ToString();
        if (SelectComboByTag(combo, exactTag))
        {
            return;
        }

        int bestDiff = int.MaxValue;
        ComboBoxItem? bestItem = null;
        foreach (object item in combo.Items)
        {
            if (item is ComboBoxItem cbi && int.TryParse(cbi.Tag?.ToString(), out int value))
            {
                int diff = Math.Abs(value - delaySeconds);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestItem = cbi;
                }
            }
        }

        if (bestItem is not null)
        {
            combo.SelectedItem = bestItem;
        }
    }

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
