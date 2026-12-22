using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using OledCare.App.Interop;
using OledCare.App.Services;
using OledCare.App.Windows;

namespace OledCare.App;

public partial class App : Application
{
    static App()
    {
        try
        {
            NativeMethods.SetProcessDpiAwarenessContext(
                NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        catch
        {
            // Ignore on older Windows 10 builds lacking PerMonitorV2 context API.
        }
    }

    private const string MutexName = @"Local\OledCare_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\OledCare_Activate_Event";
    private const int EmergencyHotkeyId = 0x4F4C;

    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private int _uiThreadId;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateCts;
    private HwndSource? _hotkeyHost;
    private nint _powerSettingNotifyHandle;
    private bool _initialConsoleDisplayOff;
    private bool _hotkeyRegistered;
    private int _nonUiCleanupExecuted;
    private int _uiCleanupExecuted;
    private volatile bool _isExplicitExit;

    private DisplayDiscoveryService? _displayService;
    private BrightnessService? _brightnessService;
    private AudioActivityService? _audioService;
    private SystemActivityService? _systemService;
    private StaticUiGuardService? _staticUiGuardService;
    private StartupService? _startupService;
    private PixelShiftService? _pixelShiftService;
    private OverlayManager? _overlayManager;
    private ProtectionOrchestrator? _orchestrator;
    private TrayIconService? _trayIconService;
    private MainWindow? _mainWindow;
    private readonly HashSet<Window> _activeUtilityWindows = [];

    public bool IsHotkeyRegistered => _hotkeyRegistered;
    public bool IsExplicitExit => _isExplicitExit;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _uiThreadId = Environment.CurrentManagedThreadId;

        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        bool smokeTestMode = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        SessionEnding += OnSessionEnding;

        if (!smokeTestMode)
        {
            _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
            _ownsMutex = createdNew;
            if (!createdNew)
            {
                _instanceMutex.Dispose();
                _instanceMutex = null;
                try
                {
                    using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
                    existingEvent.Set();
                }
                catch
                {
                    // Existing instance may still be initializing.
                }

                Shutdown(0);
                return;
            }

            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            _activateCts = new CancellationTokenSource();
            StartActivateListener(_activateCts.Token);
        }

        try
        {
            InitializeHotkeyHost();

            _displayService = new DisplayDiscoveryService();
            _brightnessService = new BrightnessService();
            _audioService = new AudioActivityService();
            _systemService = new SystemActivityService();
            _staticUiGuardService = new StaticUiGuardService();
            _startupService = new StartupService();
            _pixelShiftService = new PixelShiftService();
            _overlayManager = new OverlayManager();
            _orchestrator = new ProtectionOrchestrator(
                _displayService,
                _brightnessService,
                _audioService,
                _systemService,
                _pixelShiftService,
                _overlayManager);

            _trayIconService = new TrayIconService();
            WireTrayEvents();
            ApplyColorTheme(_orchestrator.Settings.ColorTheme);

            _orchestrator.NotificationRequested += (title, message) =>
            {
                _trayIconService?.ShowBalloon(title, message);
            };
            _orchestrator.StateUpdated += (_, _) => UpdateTrayStatus();
            _orchestrator.Start(_hotkeyHost?.Handle ?? 0);
            if (_initialConsoleDisplayOff)
            {
                _orchestrator.SetConsoleDisplayOff(true);
            }
            UpdateTrayStatus();

            _mainWindow = new MainWindow(
                this,
                _orchestrator,
                _staticUiGuardService,
                _startupService,
                _systemService);

            if (smokeTestMode)
            {
                await Task.Delay(1000);
                PerformSafeShutdownCleanup();
                Shutdown(0);
                return;
            }

            if (!startMinimized)
            {
                ShowDashboard();
            }
            else
            {
                _trayIconService.ShowBalloon("OledCare Running", "Minimized to tray. Press Ctrl+Alt+Shift+O for emergency reset.", 3000);
            }
        }
        catch (Exception ex)
        {
            PerformSafeShutdownCleanup();
            if (smokeTestMode)
            {
                Console.Error.WriteLine($"OledCare smoke test failed: {ex}");
                Shutdown(1);
                return;
            }

            MessageBox.Show(
                $"OledCare failed to start:\n\n{ex.Message}",
                "OledCare Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    public void ApplyColorTheme(OledCare.Core.Models.AppColorTheme theme)
    {
        AppThemePalette palette = ThemeManager.ApplyTheme(this, theme);
        _trayIconService?.ApplyTheme(palette);
        _mainWindow?.ApplyTheme(palette);
    }

    public void ShowDashboard()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    public void RegisterUtilityWindow(Window utilityWindow)
    {
        if (_activeUtilityWindows.Add(utilityWindow) && _activeUtilityWindows.Count == 1)
        {
            _orchestrator?.SetMaintenanceActive(true);
        }

        utilityWindow.Closed += (_, _) =>
        {
            if (_activeUtilityWindows.Remove(utilityWindow) && _activeUtilityWindows.Count == 0)
            {
                _orchestrator?.SetMaintenanceActive(false);
            }
        };
    }

    public void ExitApplication()
    {
        _isExplicitExit = true;
        PerformSafeShutdownCleanup();
        Shutdown(0);
    }

    private void InitializeHotkeyHost()
    {
        var parameters = new HwndSourceParameters("OledCareHotkeyHost")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };
        _hotkeyHost = new HwndSource(parameters);
        _hotkeyHost.AddHook(WndProc);

        _hotkeyRegistered = NativeMethods.RegisterHotKey(
            _hotkeyHost.Handle,
            EmergencyHotkeyId,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            NativeMethods.VK_O);

        Guid displayStateGuid = NativeMethods.GUID_CONSOLE_DISPLAY_STATE;
        _powerSettingNotifyHandle = NativeMethods.RegisterPowerSettingNotification(
            _hotkeyHost.Handle,
            ref displayStateGuid,
            NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam == EmergencyHotkeyId)
        {
            handled = true;
            TriggerEmergencyReset();
        }
        else if (msg == NativeMethods.WM_POWERBROADCAST &&
                 wParam == NativeMethods.PBT_POWERSETTINGCHANGE &&
                 lParam != 0)
        {
            try
            {
                var setting = Marshal.PtrToStructure<NativeMethods.POWERBROADCAST_SETTING>(lParam);
                if (setting.PowerSetting == NativeMethods.GUID_CONSOLE_DISPLAY_STATE && setting.DataLength >= 1)
                {
                    bool isOff = setting.Data == 0;
                    if (_orchestrator is not null)
                    {
                        _orchestrator.SetConsoleDisplayOff(isOff);
                    }
                    else
                    {
                        _initialConsoleDisplayOff = isOff;
                    }
                }
            }
            catch
            {
                // Ignore malformed power setting payloads.
            }
        }

        return 0;
    }

    public void TriggerEmergencyReset()
    {
        var utilityWindows = _activeUtilityWindows.ToList();
        _activeUtilityWindows.Clear();
        foreach (var win in utilityWindows)
        {
            try
            {
                win.Close();
            }
            catch
            {
                // Ignore if already closing.
            }
        }

        _orchestrator?.EmergencyReset();
    }

    private void WireTrayEvents()
    {
        if (_trayIconService is null)
        {
            return;
        }

        _trayIconService.OpenDashboardRequested += (_, _) => Dispatcher.BeginInvoke(ShowDashboard);
        _trayIconService.PauseRequested += duration => Dispatcher.BeginInvoke(() => _orchestrator?.PauseFor(duration));
        _trayIconService.ResumeRequested += (_, _) => Dispatcher.BeginInvoke(() => _orchestrator?.ResumeProtection());
        _trayIconService.BlackoutNowRequested += (_, _) => Dispatcher.BeginInvoke(() => _orchestrator?.ManualBlackoutNow());
        _trayIconService.RestDisplayOffRequested += (_, _) => Dispatcher.BeginInvoke(() => _orchestrator?.RestDisplayNow());
        _trayIconService.EmergencyResetRequested += (_, _) => Dispatcher.BeginInvoke(TriggerEmergencyReset);
        _trayIconService.ExitRequested += (_, _) => Dispatcher.BeginInvoke(ExitApplication);
    }

    private void UpdateTrayStatus()
    {
        if (_trayIconService is null || _orchestrator is null)
        {
            return;
        }

        int oledCount = _orchestrator.Displays.Count(_orchestrator.Settings.IsDisplayOled);
        string status = !_orchestrator.Settings.ProtectionEnabled
            ? "Disabled"
            : _orchestrator.IsPausedManually
                ? "Paused"
                : _orchestrator.Settings.GameModeEnabled
                    ? "Game Mode"
                    : $"Active ({oledCount} OLED)";

        _trayIconService.UpdateTooltip($"OledCare — {status}");
        _trayIconService.SetProtectionActive(_orchestrator.IsProtectionActive);
    }

    private void StartActivateListener(CancellationToken token)
    {
        if (_activateEvent is null)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            WaitHandle[] handles = [_activateEvent, token.WaitHandle];
            while (!token.IsCancellationRequested)
            {
                int index = WaitHandle.WaitAny(handles);
                if (index == 0)
                {
                    Dispatcher.BeginInvoke(ShowDashboard);
                }
                else
                {
                    break;
                }
            }
        }, token);
    }

    private void PerformSafeShutdownCleanup()
    {
        _isExplicitExit = true;

        // Thread-safe hardware/service restoration always runs once even if triggered from a background crash thread.
        if (Interlocked.Exchange(ref _nonUiCleanupExecuted, 1) == 0)
        {
            try
            {
                _activateCts?.Cancel();
                _activateCts?.Dispose();
                _activateEvent?.Dispose();
            }
            catch { }

            try { _brightnessService?.RestoreAll(); } catch { }
            try { _pixelShiftService?.RestoreAll(); } catch { }
            try { _displayService?.Dispose(); } catch { }
        }

        if (Dispatcher.CheckAccess())
        {
            PerformUiThreadCleanup();
        }
        else
        {
            try
            {
                Dispatcher.Invoke(
                    PerformUiThreadCleanup,
                    DispatcherPriority.Send,
                    CancellationToken.None,
                    TimeSpan.FromSeconds(2));
            }
            catch
            {
                // Dispatcher may already be shutting down or deadlocked; hardware teardown already ran above.
            }
        }
    }

    private void PerformUiThreadCleanup()
    {
        if (Interlocked.Exchange(ref _uiCleanupExecuted, 1) != 0)
        {
            return;
        }

        var utilityWindows = _activeUtilityWindows.ToList();
        _activeUtilityWindows.Clear();
        foreach (var win in utilityWindows)
        {
            try { win.Close(); } catch { }
        }

        try { _orchestrator?.Dispose(); } catch { }
        try { _overlayManager?.Dispose(); } catch { }
        try { _trayIconService?.Dispose(); } catch { }

        try
        {
            if (_powerSettingNotifyHandle != 0)
            {
                NativeMethods.UnregisterPowerSettingNotification(_powerSettingNotifyHandle);
                _powerSettingNotifyHandle = 0;
            }
        }
        catch { }

        try
        {
            if (_hotkeyHost is not null)
            {
                if (_hotkeyRegistered)
                {
                    NativeMethods.UnregisterHotKey(_hotkeyHost.Handle, EmergencyHotkeyId);
                    _hotkeyRegistered = false;
                }
                _hotkeyHost.RemoveHook(WndProc);
                _hotkeyHost.Dispose();
                _hotkeyHost = null;
            }
        }
        catch { }

        try
        {
            _mainWindow?.Close();
            _mainWindow = null;
        }
        catch { }

        try
        {
            if (_instanceMutex is not null && _ownsMutex && Environment.CurrentManagedThreadId == _uiThreadId)
            {
                _instanceMutex.ReleaseMutex();
                _ownsMutex = false;
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        PerformSafeShutdownCleanup();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        PerformSafeShutdownCleanup();
        e.Handled = true;
        MessageBox.Show(
            $"OledCare encountered an unexpected error and safely cleared all overlays:\n\n{e.Exception.Message}",
            "OledCare Safety Reset",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        Shutdown(1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        PerformSafeShutdownCleanup();
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        PerformSafeShutdownCleanup();
    }
}
