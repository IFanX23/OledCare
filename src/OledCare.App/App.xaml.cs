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
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateCts;
    private HwndSource? _hotkeyHost;
    private bool _hotkeyRegistered;
    private bool _cleanupExecuted;
    private bool _isExplicitExit;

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
    private Window? _activeUtilityWindow;

    public bool IsHotkeyRegistered => _hotkeyRegistered;
    public bool IsExplicitExit => _isExplicitExit;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        bool smokeTestMode = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        SessionEnding += OnSessionEnding;

        if (!smokeTestMode)
        {
            _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
            if (!createdNew)
            {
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

            _orchestrator.NotificationRequested += (title, message) =>
            {
                _trayIconService?.ShowBalloon(title, message);
            };
            _orchestrator.StateUpdated += (_, _) => UpdateTrayTooltip();
            _orchestrator.Start(_hotkeyHost?.Handle ?? 0);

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
        _activeUtilityWindow = utilityWindow;
        _orchestrator?.SetMaintenanceActive(true);
        utilityWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeUtilityWindow, utilityWindow))
            {
                _activeUtilityWindow = null;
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
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam == EmergencyHotkeyId)
        {
            handled = true;
            TriggerEmergencyReset();
        }

        return 0;
    }

    public void TriggerEmergencyReset()
    {
        if (_activeUtilityWindow is not null)
        {
            try
            {
                _activeUtilityWindow.Close();
            }
            catch
            {
                // Ignore if already closing.
            }
            _activeUtilityWindow = null;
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

    private void UpdateTrayTooltip()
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
        if (_cleanupExecuted)
        {
            return;
        }

        _cleanupExecuted = true;
        _isExplicitExit = true;

        try
        {
            _activateCts?.Cancel();
            _activateCts?.Dispose();
            _activateEvent?.Dispose();
        }
        catch { }

        try
        {
            if (_activeUtilityWindow is not null)
            {
                _activeUtilityWindow.Close();
                _activeUtilityWindow = null;
            }
        }
        catch { }

        try { _orchestrator?.Dispose(); } catch { }
        try { _overlayManager?.Dispose(); } catch { }
        try { _brightnessService?.RestoreAll(); } catch { }
        try { _pixelShiftService?.RestoreAll(); } catch { }
        try { _displayService?.Dispose(); } catch { }
        try { _trayIconService?.Dispose(); } catch { }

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
            _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
            _instanceMutex = null;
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
