using System.Windows.Threading;
using Microsoft.Win32;
using OledCare.App.Interop;
using OledCare.Core.Logic;
using OledCare.Core.Models;
using OledCare.Core.Storage;

namespace OledCare.App.Services;

public sealed record ActivityLogEntry(DateTime TimestampLocal, string Message);

internal sealed class HardwareDimController
{
    private readonly BrightnessService _brightnessService;
    private readonly object _lock = new();
    private readonly Dictionary<string, int> _targets = new(StringComparer.OrdinalIgnoreCase);

    public HardwareDimController(BrightnessService brightnessService)
    {
        _brightnessService = brightnessService;
    }

    public Task? Update(
        DisplayInfo display,
        PowerProfileSettings activeProfile,
        IdleStage targetStage,
        bool suppressDim)
    {
        int? hwTarget = ProtectionOrchestrator.ResolveHardwareDimTarget(
            activeProfile,
            display.HardwareBrightnessSupported,
            targetStage);

        if (suppressDim || !hwTarget.HasValue)
        {
            return RestoreIfDimmed(display);
        }

        lock (_lock)
        {
            if (!_targets.TryGetValue(display.HardwareId, out int lastTarget) ||
                lastTarget != hwTarget.Value)
            {
                _targets[display.HardwareId] = hwTarget.Value;
                return _brightnessService.DimDisplayAsync(display, hwTarget.Value);
            }
        }

        return null;
    }

    public Task? RestoreIfDimmed(DisplayInfo display)
    {
        lock (_lock)
        {
            if (_targets.Remove(display.HardwareId))
            {
                return _brightnessService.RestoreDisplayAsync(display);
            }
        }

        return null;
    }

    public void RestoreAllAsync()
    {
        lock (_lock)
        {
            _targets.Clear();
            _ = _brightnessService.RestoreAllAsync();
        }
    }

    public void RestoreAll()
    {
        lock (_lock)
        {
            _targets.Clear();
        }

        _brightnessService.RestoreAll();
    }
}

internal sealed class InputActivityTracker
{
    private bool _cursorInitialized;
    private bool _tickInitialized;
    private int _lastCursorX;
    private int _lastCursorY;
    private int _prevRawCursorX;
    private int _prevRawCursorY;
    private uint _lastInputTick;

    public bool PeekInputTickAdvanced(uint currentInputTick) =>
        _tickInitialized && currentInputTick != _lastInputTick;

    public (bool AnyActivity, bool CursorOrClickActivity) Evaluate(
        int cursorX,
        int cursorY,
        bool validCursor,
        uint currentInputTick,
        bool mouseButtonActivity,
        bool keyboardActivity,
        int deadzonePx)
    {
        bool firstTick = !_tickInitialized;
        bool inputTickAdvanced = _tickInitialized && currentInputTick != _lastInputTick;
        _tickInitialized = true;
        _lastInputTick = currentInputTick;

        bool rawCursorMoved = false;
        bool realCursorMoved = false;
        bool firstCursor = false;

        if (validCursor)
        {
            if (!_cursorInitialized)
            {
                _cursorInitialized = true;
                firstCursor = true;
                _lastCursorX = cursorX;
                _lastCursorY = cursorY;
                _prevRawCursorX = cursorX;
                _prevRawCursorY = cursorY;
            }
            else
            {
                rawCursorMoved = cursorX != _prevRawCursorX || cursorY != _prevRawCursorY;
                _prevRawCursorX = cursorX;
                _prevRawCursorY = cursorY;

                int dx = cursorX - _lastCursorX;
                int dy = cursorY - _lastCursorY;
                int distSq = dx * dx + dy * dy;
                int deadzone = Math.Max(0, deadzonePx);
                if (distSq > deadzone * deadzone)
                {
                    realCursorMoved = true;
                    _lastCursorX = cursorX;
                    _lastCursorY = cursorY;
                }
            }
        }

        if (firstTick || (firstCursor && !mouseButtonActivity && !keyboardActivity))
        {
            return (false, false);
        }

        // Keyboard and fast-click signals stay independent from sub-deadzone cursor jitter.
        bool nonCursorOrClickInput =
            (inputTickAdvanced && (!rawCursorMoved || !validCursor)) ||
            mouseButtonActivity ||
            keyboardActivity;
        bool anyActivity = realCursorMoved || nonCursorOrClickInput;
        bool cursorOrClickActivity = realCursorMoved || mouseButtonActivity;
        return (anyActivity, cursorOrClickActivity);
    }
}

public sealed class ProtectionOrchestrator : IDisposable
{
    private readonly DisplayDiscoveryService _displayService;
    private readonly BrightnessService _brightnessService;
    private readonly AudioActivityService _audioService;
    private readonly SystemActivityService _systemService;
    private readonly PixelShiftService _pixelShiftService;
    private readonly OverlayManager _overlayManager;
    private readonly DispatcherTimer _timer;
    private readonly NativeMethods.WinEventDelegate _winEventDelegate;
    private readonly nint _foregroundHook;
    private readonly nint _moveSizeStartHook;
    private readonly nint _moveSizeEndHook;

    private readonly Dictionary<string, DisplayRuntimeState> _runtimeStates =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly HardwareDimController _hardwareDimController;
    private readonly InputActivityTracker _inputTracker = new();

    private readonly List<ActivityLogEntry> _recentLog = [];
    private readonly string _settingsPath;
    private readonly string _usageStatsPath;

    private IReadOnlyList<DisplayInfo> _displays = [];
    private volatile IReadOnlyList<ActiveAudioSession> _lastAudioSessions = [];
    private DateTime _lastAudioPollUtc = DateTime.MinValue;
    private DateTime _lastBrightnessPollUtc = DateTime.MinValue;
    private DateTime _lastDesktopCheckUtc = DateTime.MinValue;
    private DateTime _lastTickUtc = DateTime.UtcNow;
    private DateTime _lastUsageSaveUtc = DateTime.UtcNow;
    private DateTime _lastSuspendUtc = DateTime.MinValue;
    private DateTime _manualBlackoutGraceUntilUtc = DateTime.MinValue;

    private int _audioPollInFlight;
    private int _brightnessPollInFlight;
    private volatile bool _sessionLocked;
    private volatile bool _desktopInaccessible;
    private volatile bool _consoleDisplayOff;
    private bool _isUserDragging;
    private bool _maintenanceActive;
    private bool _manualBlackoutActive;
    private bool _pauseUntilRestart;
    private DateTime? _manualPauseUntilUtc;
    private nint _hostHwnd;
    private volatile bool _disposed;

    public AppSettings Settings { get; private set; }
    public UsageStatsData UsageStats { get; private set; }
    public IReadOnlyList<DisplayInfo> Displays => _displays;
    public IReadOnlyList<ActivityLogEntry> RecentLog => _recentLog;
    public PowerStatusInfo PowerStatus { get; private set; } = new(false, 100);
    public bool IsPausedManually => _pauseUntilRestart || (_manualPauseUntilUtc.HasValue && DateTime.UtcNow < _manualPauseUntilUtc.Value);
    public DateTime? ManualPauseUntilUtc => _manualPauseUntilUtc;
    public bool IsPausedUntilRestart => _pauseUntilRestart;
    public bool IsProtectionActive => ComputeIsProtectionActive(
        Settings.ProtectionEnabled,
        IsPausedManually,
        Settings.GameModeEnabled,
        Displays.Count(Settings.IsDisplayOled));
    public int TrackedPixelShiftWindows => _pixelShiftService.TrackedWindowCount;

    internal static bool ComputeIsProtectionActive(
        bool protectionEnabled,
        bool isPausedManually,
        bool gameModeEnabled,
        int oledDisplayCount) =>
        protectionEnabled && !isPausedManually && !gameModeEnabled && oledDisplayCount > 0;

    public event EventHandler? StateUpdated;
    public event Action<string, string>? NotificationRequested;

    public ProtectionOrchestrator(
        DisplayDiscoveryService displayService,
        BrightnessService brightnessService,
        AudioActivityService audioService,
        SystemActivityService systemService,
        PixelShiftService pixelShiftService,
        OverlayManager overlayManager)
    {
        _displayService = displayService;
        _brightnessService = brightnessService;
        _audioService = audioService;
        _systemService = systemService;
        _pixelShiftService = pixelShiftService;
        _overlayManager = overlayManager;

        _settingsPath = JsonFileStore.SettingsPath();
        _usageStatsPath = JsonFileStore.UsageStatsPath();
        _hardwareDimController = new HardwareDimController(_brightnessService);

        Settings = JsonFileStore.Load(_settingsPath, AppSettings.CreateDefault);
        UsageStats = JsonFileStore.Load(_usageStatsPath, () => new UsageStatsData());

        _displayService.DisplaysChanged += OnDisplaysChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        _winEventDelegate = OnWinEvent;
        _foregroundHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            0,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _moveSizeStartHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MOVESIZESTART,
            NativeMethods.EVENT_SYSTEM_MOVESIZESTART,
            0,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _moveSizeEndHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
            NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
            0,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _timer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _timer.Tick += OnTick;
    }

    public void Start(nint hostHwnd)
    {
        _hostHwnd = hostHwnd;
        _systemService.ResetKeyInputLatches();
        _desktopInaccessible = !_systemService.IsDesktopAccessible();
        _lastDesktopCheckUtc = DateTime.UtcNow;
        RefreshDisplays();
        AddLog("OledCare protection started.");
        _timer.Start();
        OnTick(this, EventArgs.Empty);
    }

    public void SetConsoleDisplayOff(bool isOff)
    {
        _consoleDisplayOff = isOff;
        if (!isOff)
        {
            DispatchToUi(() =>
            {
                DateTime now = DateTime.UtcNow;
                foreach (var st in _runtimeStates.Values)
                {
                    st.LastActivityUtc = now;
                }
            });
        }
    }

    public void RefreshDisplays()
    {
        _displays = _displayService.DiscoverDisplays();
        var ids = _displays.Select(d => d.HardwareId).ToList();
        _overlayManager.PruneDisconnected(ids);

        DateTime nowUtc = DateTime.UtcNow;
        foreach (var d in _displays)
        {
            if (!_runtimeStates.ContainsKey(d.HardwareId))
            {
                _runtimeStates[d.HardwareId] = new DisplayRuntimeState
                {
                    HardwareId = d.HardwareId,
                    LastActivityUtc = nowUtc
                };
            }

            UsageStats.GetOrCreate(d.HardwareId, d.DisplayTitle);
        }

        _ = _brightnessService.ProbeAllDisplaysAsync(_displays);
        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public DisplayRuntimeState GetRuntimeState(string hardwareId)
    {
        if (!_runtimeStates.TryGetValue(hardwareId, out var state))
        {
            state = new DisplayRuntimeState
            {
                HardwareId = hardwareId,
                LastActivityUtc = DateTime.UtcNow
            };
            _runtimeStates[hardwareId] = state;
        }

        return state;
    }

    public void SaveSettings()
    {
        if (!JsonFileStore.TrySaveAtomic(_settingsPath, Settings, out string? error))
        {
            AddLog($"Failed to save settings: {error}");
        }

        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void SaveUsageStats()
    {
        if (!JsonFileStore.TrySaveAtomic(_usageStatsPath, UsageStats, out string? error))
        {
            AddLog($"Failed to save usage stats: {error}");
        }
    }

    public void ResetSettingsToDefault()
    {
        Settings = AppSettings.CreateDefault();
        SaveSettings();
        _pixelShiftService.RestoreAll();
        AddLog("Settings reset to defaults.");
    }

    public void SetMaintenanceActive(bool active)
    {
        _maintenanceActive = active;
        if (active)
        {
            _overlayManager.ClearAllOverlays();
            _hardwareDimController.RestoreAllAsync();
            AddLog("Protection paused for maintenance tool.");
        }
        else
        {
            DateTime now = DateTime.UtcNow;
            foreach (var st in _runtimeStates.Values)
            {
                st.LastActivityUtc = now;
            }
            AddLog("Maintenance complete — protection resumed.");
        }

        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void PauseFor(TimeSpan? duration)
    {
        _manualBlackoutActive = false;
        if (duration is null)
        {
            _pauseUntilRestart = true;
            _manualPauseUntilUtc = null;
            AddLog("Protection paused until restart.");
        }
        else
        {
            _pauseUntilRestart = false;
            _manualPauseUntilUtc = DateTime.UtcNow.Add(duration.Value);
            AddLog($"Protection paused for {(int)duration.Value.TotalMinutes} min.");
        }

        _overlayManager.ClearAllOverlays();
        _hardwareDimController.RestoreAllAsync();
        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void ResumeProtection()
    {
        _pauseUntilRestart = false;
        _manualPauseUntilUtc = null;
        _manualBlackoutActive = false;
        Settings.ProtectionEnabled = true;
        Settings.GameModeEnabled = false;
        DateTime now = DateTime.UtcNow;
        foreach (var st in _runtimeStates.Values)
        {
            st.LastActivityUtc = now;
        }
        SaveSettings();
        AddLog("Protection resumed.");
    }

    public void ManualBlackoutNow()
    {
        _manualBlackoutActive = true;
        _manualBlackoutGraceUntilUtc = DateTime.UtcNow.AddMilliseconds(800);
        AddLog("Manual OLED blackout activated.");
        OnTick(this, EventArgs.Empty);
    }

    public void RestDisplayNow()
    {
        foreach (var d in _displays.Where(Settings.IsDisplayOled))
        {
            var rec = UsageStats.GetOrCreate(d.HardwareId, d.DisplayTitle);
            rec.ResetCycle(DateTime.UtcNow);
            var st = GetRuntimeState(d.HardwareId);
            st.RestReminderDue = false;
            st.ContinuousRestSeconds = 0;
        }

        SaveUsageStats();
        AddLog("Sending display-off signal for panel rest cycle.");
        _systemService.TriggerHardwareDisplayOff(_hostHwnd);
        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void MarkDisplayRested(string hardwareId)
    {
        var rec = UsageStats.Displays.GetValueOrDefault(hardwareId);
        rec?.ResetCycle(DateTime.UtcNow);

        var st = GetRuntimeState(hardwareId);
        st.RestReminderDue = false;
        st.ContinuousRestSeconds = 0;
        st.SnoozeUntilUtc = null;
        SaveUsageStats();
        AddLog("Rest cycle counter reset manually.");
        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void SnoozeRestReminder(string hardwareId, TimeSpan duration)
    {
        var st = GetRuntimeState(hardwareId);
        st.SnoozeUntilUtc = DateTime.UtcNow.Add(duration);
        st.RestReminderDue = false;
        AddLog($"Rest reminder snoozed for {(int)duration.TotalMinutes} min.");
        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void EmergencyReset()
    {
        _manualBlackoutActive = false;
        _maintenanceActive = false;
        _pauseUntilRestart = false;
        _manualPauseUntilUtc = null;
        _overlayManager.ClearAllOverlays();
        _hardwareDimController.RestoreAllAsync();
        int restoredWindows = _pixelShiftService.RestoreAll();

        DateTime now = DateTime.UtcNow;
        foreach (var st in _runtimeStates.Values)
        {
            st.LastActivityUtc = now;
            st.Stage = IdleStage.Active;
            st.CurrentOpacity = 0;
            st.FocusDimActive = false;
        }

        AddLog($"Emergency reset complete (Ctrl+Alt+Shift+O). Restored {restoredWindows} shifted window(s).");
        NotificationRequested?.Invoke("OledCare Emergency Reset", "All overlays cleared, brightness and shifted windows restored.");
        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public int RestorePixelShiftedWindows()
    {
        int restored = _pixelShiftService.RestoreAll();
        AddLog($"Restored {restored} pixel-shifted window(s).");
        StateUpdated?.Invoke(this, EventArgs.Empty);
        return restored;
    }

    public void NotifyPixelShiftDisabled()
    {
        int restored = _pixelShiftService.RestoreAll();
        if (restored > 0)
        {
            AddLog($"Pixel shift disabled — restored {restored} window(s).");
        }
    }

    public void AddLog(string message)
    {
        _recentLog.Insert(0, new ActivityLogEntry(DateTime.Now, message));
        if (_recentLog.Count > 40)
        {
            _recentLog.RemoveAt(_recentLog.Count - 1);
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        DateTime nowUtc = DateTime.UtcNow;
        double deltaSeconds = Math.Clamp((nowUtc - _lastTickUtc).TotalSeconds, 0, 10);
        _lastTickUtc = nowUtc;

        if (_manualPauseUntilUtc.HasValue && nowUtc >= _manualPauseUntilUtc.Value)
        {
            _manualPauseUntilUtc = null;
            AddLog("Timed pause ended — protection resumed.");
        }

        PowerStatus = _systemService.GetPowerStatus();
        PowerProfileSettings activeProfile = PowerStatus.IsOnBattery ? Settings.BatteryProfile : Settings.AcProfile;
        var fgInfo = _systemService.GetForegroundWindowInfo();

        if ((nowUtc - _lastDesktopCheckUtc).TotalSeconds >= 1.0)
        {
            _lastDesktopCheckUtc = nowUtc;
            _desktopInaccessible = !_systemService.IsDesktopAccessible();
        }

        bool effectiveSessionLocked = _sessionLocked || _desktopInaccessible;

        DetectUserActivity(nowUtc, fgInfo);

        if (Settings.PauseOnMediaOrCall && (nowUtc - _lastAudioPollUtc).TotalSeconds >= 2.0)
        {
            _lastAudioPollUtc = nowUtc;
            ScheduleAudioPoll();
        }
        else if (!Settings.PauseOnMediaOrCall)
        {
            _lastAudioSessions = [];
        }

        if (!effectiveSessionLocked &&
            !_consoleDisplayOff &&
            (nowUtc - _lastBrightnessPollUtc).TotalSeconds >= 30.0)
        {
            _lastBrightnessPollUtc = nowUtc;
            ScheduleBrightnessRefresh();
        }

        var audioSessions = _lastAudioSessions;
        bool displayRequired = Settings.PauseOnMediaOrCall && _systemService.IsDisplayRequired();
        var pixelShiftEligibleDisplays = new List<DisplayInfo>();
        DateTime nowLocal = DateTime.Now;

        foreach (var display in _displays)
        {
            bool isOled = Settings.IsDisplayOled(display);
            var state = GetRuntimeState(display.HardwareId);

            if (!isOled)
            {
                state.Stage = IdleStage.Active;
                state.PauseReason = PauseReason.None;
                state.PauseDetail = "Not marked OLED";
                state.CurrentOpacity = 0;
                state.FocusDimActive = false;
                _overlayManager.UpdateIdleOverlay(display, IdleStage.Active, 0, Settings.ScreensaverMode, Settings.ExcludeOverlaysFromCapture);
                _overlayManager.UpdateFocusDimOverlay(display, false, fgInfo, 0, Settings.ExcludeOverlaysFromCapture);
                _hardwareDimController.RestoreIfDimmed(display);
                continue;
            }

            var (pauseReason, pauseDetail) = EvaluatePauseReason(display, fgInfo, displayRequired, effectiveSessionLocked, audioSessions);
            state.PauseReason = pauseReason;
            state.PauseDetail = pauseDetail;
            state.IdleSeconds = Math.Max(0, (nowUtc - state.LastActivityUtc).TotalSeconds);

            IdleStage targetStage;
            double targetOpacity;

            if (_manualBlackoutActive && pauseReason is not PauseReason.MaintenanceActive)
            {
                targetStage = IdleStage.Blackout;
                targetOpacity = 1.0;
            }
            else
            {
                (targetStage, targetOpacity) = IdleStateMachine.Evaluate(state.IdleSeconds, activeProfile, pauseReason);
            }

            state.Stage = targetStage;
            state.CurrentOpacity = targetOpacity;

            // Idle dim / blackout overlay
            _overlayManager.UpdateIdleOverlay(
                display,
                targetStage,
                targetOpacity,
                Settings.ScreensaverMode,
                Settings.ExcludeOverlaysFromCapture);

            // Hardware backlight dimming (only during Dimmed or Blackout)
            _hardwareDimController.Update(display, activeProfile, targetStage, suppressDim: effectiveSessionLocked);

            // Active-Window Focus Dimming (strictly non-topmost behind activeHwnd)
            bool showFocusDim =
                Settings.FocusDimEnabled &&
                Settings.ProtectionEnabled &&
                !IsPausedManually &&
                !Settings.GameModeEnabled &&
                !_maintenanceActive &&
                !effectiveSessionLocked &&
                targetStage == IdleStage.Active &&
                pauseReason == PauseReason.None &&
                !_systemService.IsShellOrSelfWindow(fgInfo);

            state.FocusDimActive = showFocusDim;
            _overlayManager.UpdateFocusDimOverlay(
                display,
                showFocusDim,
                fgInfo,
                Settings.FocusDimOpacity,
                Settings.ExcludeOverlaysFromCapture);

            // Usage & rest-cycle tracking
            bool isResting = targetStage == IdleStage.Blackout || effectiveSessionLocked || _consoleDisplayOff;
            var usageRecord = UsageStats.GetOrCreate(display.HardwareId, display.DisplayTitle);
            bool notifyDue = ApplyUsageAndRestStep(
                usageRecord,
                state,
                isResting,
                deltaSeconds,
                Settings.GetNominalBrightness(display),
                Settings,
                nowUtc,
                nowLocal,
                out bool cycleAutoReset);

            if (cycleAutoReset)
            {
                AddLog($"Auto-reset rest cycle on {display.DisplayTitle}.");
            }
            else if (notifyDue)
            {
                NotificationRequested?.Invoke(
                    "OLED Rest Cycle Recommended",
                    $"{display.DisplayTitle} has been active for {usageRecord.CurrentCycleActiveMinutes / 60.0:0.0}h. Consider resting the display for {Settings.RestAutoResetMinutes} min.");
            }

            if (IsDisplayEligibleForPixelShift(targetStage, pauseReason, state.IdleSeconds, Settings.PixelShiftIdleThresholdSeconds))
            {
                pixelShiftEligibleDisplays.Add(display);
            }
        }

        if (Settings.PixelShiftEnabled &&
            Settings.ProtectionEnabled &&
            !IsPausedManually &&
            !_maintenanceActive &&
            !effectiveSessionLocked &&
            pixelShiftEligibleDisplays.Count > 0)
        {
            _pixelShiftService.Tick(pixelShiftEligibleDisplays, Settings, _isUserDragging, nowUtc);
        }

        if ((nowUtc - _lastUsageSaveUtc).TotalSeconds >= 60)
        {
            _lastUsageSaveUtc = nowUtc;
            SaveUsageStats();
        }

        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void ScheduleAudioPoll()
    {
        if (Interlocked.CompareExchange(ref _audioPollInFlight, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                if (_disposed || !Settings.PauseOnMediaOrCall)
                {
                    return;
                }

                var sessions = _audioService.GetActiveAudioSessions();
                if (!_disposed && Settings.PauseOnMediaOrCall)
                {
                    _lastAudioSessions = sessions;
                }
            }
            catch
            {
                // Keep last known sessions if a transient audio driver glitch occurs.
            }
            finally
            {
                Volatile.Write(ref _audioPollInFlight, 0);
            }
        });
    }

    private void ScheduleBrightnessRefresh()
    {
        var displays = _displays;
        if (!displays.Any(d => d.HardwareBrightnessSupported))
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _brightnessPollInFlight, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (!_disposed)
                {
                    await _brightnessService.RefreshUndimmedBrightnessAsync(displays).ConfigureAwait(false);
                }
            }
            catch
            {
                // Ignore transient WMI/DDC polling errors.
            }
            finally
            {
                Volatile.Write(ref _brightnessPollInFlight, 0);
            }
        });
    }

    private void DetectUserActivity(DateTime nowUtc, ForegroundWindowInfo fgInfo)
    {
        var (cx, cy, validCursor) = _systemService.GetCursorPosition();
        nint cursorMonitor = validCursor ? _systemService.GetMonitorAtPoint(cx, cy) : 0;
        uint currentTick = _systemService.GetLastInputTick();

        bool mouseButtonActivity = false;
        bool keyboardActivity = false;
        if (_inputTracker.PeekInputTickAdvanced(currentTick))
        {
            (mouseButtonActivity, keyboardActivity) = _systemService.PollNonCursorInputActivity();
        }

        var (anyActivity, cursorOrClickActivity) = _inputTracker.Evaluate(
            cx,
            cy,
            validCursor,
            currentTick,
            mouseButtonActivity,
            keyboardActivity,
            Settings.MouseJitterDeadzonePx);

        if (!anyActivity)
        {
            return;
        }

        if (_manualBlackoutActive && nowUtc > _manualBlackoutGraceUntilUtc)
        {
            _manualBlackoutActive = false;
            AddLog("Woke from manual blackout.");
        }

        if (!Settings.IndependentPerDisplayIdle)
        {
            foreach (var st in _runtimeStates.Values)
            {
                st.LastActivityUtc = nowUtc;
            }
            return;
        }

        nint targetMonitor = cursorOrClickActivity ? cursorMonitor : fgInfo.MonitorHandle;
        if (targetMonitor == 0)
        {
            targetMonitor = cursorMonitor;
        }

        var display = _displays.FirstOrDefault(d => d.MonitorHandle == targetMonitor);
        if (display is not null)
        {
            GetRuntimeState(display.HardwareId).LastActivityUtc = nowUtc;
        }
    }

    internal static (PauseReason Reason, string Detail) EvaluatePauseReasonCore(
        bool maintenanceActive,
        bool sessionLocked,
        bool protectionEnabled,
        bool isPausedManually,
        bool pauseUntilRestart,
        bool gameModeEnabled,
        DisplayInfo display,
        ForegroundWindowInfo fgInfo,
        IReadOnlyCollection<string> processWhitelist,
        bool pauseOnFullscreen,
        Func<(bool IsFullscreen, string AppName)> fullscreenProbe,
        bool pauseOnMediaOrCall,
        IReadOnlyList<ActiveAudioSession> audioSessions,
        bool displayRequired)
    {
        if (maintenanceActive)
        {
            return (PauseReason.MaintenanceActive, "Maintenance tool active");
        }

        if (sessionLocked)
        {
            return (PauseReason.SessionLocked, "Windows session locked");
        }

        if (!protectionEnabled)
        {
            return (PauseReason.GlobalDisabled, "Protection turned off");
        }

        if (isPausedManually)
        {
            return (PauseReason.ManualPause, pauseUntilRestart ? "Paused until restart" : "Timed pause");
        }

        if (gameModeEnabled)
        {
            return (PauseReason.GameMode, "Game Mode active");
        }

        // Check whitelist against foreground app on this display.
        if (fgInfo.MonitorHandle == display.MonitorHandle &&
            !string.IsNullOrWhiteSpace(fgInfo.ProcessName) &&
            ProcessWhitelistMatcher.IsWhitelisted(fgInfo.ProcessName, processWhitelist))
        {
            return (PauseReason.WhitelistedProcess, $"Whitelisted: {fgInfo.ProcessName}");
        }

        // Check fullscreen app/game on this display.
        if (pauseOnFullscreen)
        {
            var (isFs, fsApp) = fullscreenProbe();
            if (isFs)
            {
                return (PauseReason.FullscreenApp, string.IsNullOrWhiteSpace(fsApp) ? "Fullscreen app" : $"Fullscreen: {fsApp}");
            }
        }

        // Check active media/call audio mapped to this display, or global ES_DISPLAY_REQUIRED.
        if (pauseOnMediaOrCall)
        {
            foreach (var session in audioSessions)
            {
                if (session.MonitorHandles.Contains(display.MonitorHandle))
                {
                    return (PauseReason.MediaOrCall, $"Audio active: {session.ProcessName}");
                }
            }

            if (displayRequired && fgInfo.MonitorHandle == display.MonitorHandle)
            {
                return (PauseReason.MediaOrCall, "App requested display awake");
            }
        }

        return (PauseReason.None, string.Empty);
    }

    internal static bool IsDisplayEligibleForPixelShift(
        IdleStage stage,
        PauseReason pauseReason,
        double idleSeconds,
        int thresholdSeconds) =>
        stage == IdleStage.Active &&
        pauseReason == PauseReason.None &&
        idleSeconds >= thresholdSeconds;

    internal static bool ShouldResetCycleAfterSleep(double sleepMinutes, int restAutoResetMinutes) =>
        sleepMinutes >= restAutoResetMinutes;

    internal static bool ApplyUsageAndRestStep(
        DisplayUsageRecord usageRecord,
        DisplayRuntimeState state,
        bool isResting,
        double deltaSeconds,
        int nominalBrightness,
        AppSettings settings,
        DateTime nowUtc,
        DateTime nowLocal,
        out bool cycleAutoReset)
    {
        cycleAutoReset = false;
        if (isResting)
        {
            state.ContinuousRestSeconds += deltaSeconds;
            if (WearCalculator.ShouldAutoResetCycle(state.ContinuousRestSeconds, settings.RestAutoResetMinutes) &&
                usageRecord.CurrentCycleActiveMinutes > 0)
            {
                usageRecord.ResetCycle(nowUtc);
                state.RestReminderDue = false;
                state.SnoozeUntilUtc = null;
                cycleAutoReset = true;
            }

            return false;
        }

        state.ContinuousRestSeconds = 0;
        usageRecord.AddActiveMinutes(deltaSeconds / 60.0, nominalBrightness, nowLocal);

        bool due = settings.RestReminderEnabled &&
                   WearCalculator.IsRestReminderDue(
                       usageRecord.CurrentCycleActiveMinutes,
                       settings.RestReminderHours,
                       nowUtc,
                       state.SnoozeUntilUtc);

        state.RestReminderDue = due;
        if (due && (!state.LastNotifiedCycleUtc.HasValue || (nowUtc - state.LastNotifiedCycleUtc.Value).TotalMinutes >= 30))
        {
            state.LastNotifiedCycleUtc = nowUtc;
            return true;
        }

        return false;
    }

    private (PauseReason Reason, string Detail) EvaluatePauseReason(
        DisplayInfo display,
        ForegroundWindowInfo fgInfo,
        bool displayRequired,
        bool effectiveSessionLocked,
        IReadOnlyList<ActiveAudioSession> audioSessions) =>
        EvaluatePauseReasonCore(
            _maintenanceActive,
            effectiveSessionLocked,
            Settings.ProtectionEnabled,
            IsPausedManually,
            _pauseUntilRestart,
            Settings.GameModeEnabled,
            display,
            fgInfo,
            Settings.ProcessWhitelist,
            Settings.PauseOnFullscreen,
            () =>
            {
                bool fs = _systemService.IsFullscreenOnMonitor(display, out string fsApp);
                return (fs, fsApp);
            },
            Settings.PauseOnMediaOrCall,
            audioSessions,
            displayRequired);

    internal static int? ResolveHardwareDimTarget(
        PowerProfileSettings activeProfile,
        bool hardwareBrightnessSupported,
        IdleStage targetStage)
    {
        if (!activeProfile.HardwareBacklightDimEnabled || !hardwareBrightnessSupported)
        {
            return null;
        }

        return targetStage switch
        {
            IdleStage.Dimmed => Math.Clamp(activeProfile.HardwareBacklightDimPercent, 0, 100),
            IdleStage.Blackout => 0,
            _ => null
        };
    }

    private void DispatchToUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            if (!_disposed)
            {
                action();
            }
            return;
        }

        dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                action();
            }
        });
    }

    private void OnWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZESTART)
        {
            _isUserDragging = true;
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZEEND)
        {
            _isUserDragging = false;
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND && hwnd != 0 && Settings.FocusDimEnabled)
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                {
                    OnTick(this, EventArgs.Empty);
                }
            });
        }
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                RefreshDisplays();
                AddLog("Display configuration changed — refreshed monitors.");
            }
        });
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        DispatchToUi(() => HandlePowerModeChanged(e.Mode));
    }

    private void HandlePowerModeChanged(PowerModes mode)
    {
        if (mode == PowerModes.Suspend)
        {
            _lastSuspendUtc = DateTime.UtcNow;
            SaveUsageStats();
        }
        else if (mode == PowerModes.Resume)
        {
            DateTime now = DateTime.UtcNow;
            if (_lastSuspendUtc != DateTime.MinValue)
            {
                double sleepMinutes = (now - _lastSuspendUtc).TotalMinutes;
                if (ShouldResetCycleAfterSleep(sleepMinutes, Settings.RestAutoResetMinutes))
                {
                    foreach (var rec in UsageStats.Displays.Values)
                    {
                        rec.ResetCycle(now);
                    }
                    foreach (var st in _runtimeStates.Values)
                    {
                        st.RestReminderDue = false;
                        st.ContinuousRestSeconds = 0;
                        st.LastActivityUtc = now;
                    }
                    AddLog($"Resumed after {sleepMinutes:0} min sleep — rest cycles reset.");
                }
            }
            _lastSuspendUtc = DateTime.MinValue;
            SaveUsageStats();
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _sessionLocked = true;
        }

        DispatchToUi(() => HandleSessionSwitch(e.Reason));
    }

    private void HandleSessionSwitch(SessionSwitchReason reason)
    {
        if (reason == SessionSwitchReason.SessionLock)
        {
            _sessionLocked = true;
            _overlayManager.ClearAllOverlays();
            _hardwareDimController.RestoreAllAsync();
        }
        else if (reason == SessionSwitchReason.SessionUnlock)
        {
            _sessionLocked = false;
            DateTime now = DateTime.UtcNow;
            foreach (var st in _runtimeStates.Values)
            {
                st.LastActivityUtc = now;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;

        _displayService.DisplaysChanged -= OnDisplaysChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        if (_foregroundHook != 0) NativeMethods.UnhookWinEvent(_foregroundHook);
        if (_moveSizeStartHook != 0) NativeMethods.UnhookWinEvent(_moveSizeStartHook);
        if (_moveSizeEndHook != 0) NativeMethods.UnhookWinEvent(_moveSizeEndHook);

        _overlayManager.ClearAllOverlays();
        _hardwareDimController.RestoreAll();
        _pixelShiftService.RestoreAll();
        SaveUsageStats();
    }
}
