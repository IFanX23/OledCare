using System.Windows.Threading;
using Microsoft.Win32;
using OledCare.App.Interop;
using OledCare.Core.Logic;
using OledCare.Core.Models;
using OledCare.Core.Storage;

namespace OledCare.App.Services;

public sealed record ActivityLogEntry(DateTime TimestampLocal, string Message);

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

    private readonly Dictionary<string, bool> _hardwareDimmedMap =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly List<ActivityLogEntry> _recentLog = [];
    private readonly string _settingsPath;
    private readonly string _usageStatsPath;

    private IReadOnlyList<DisplayInfo> _displays = [];
    private IReadOnlyList<ActiveAudioSession> _lastAudioSessions = [];
    private DateTime _lastAudioPollUtc = DateTime.MinValue;
    private DateTime _lastTickUtc = DateTime.UtcNow;
    private DateTime _lastUsageSaveUtc = DateTime.UtcNow;
    private DateTime _lastSuspendUtc = DateTime.MinValue;
    private DateTime _manualBlackoutGraceUntilUtc = DateTime.MinValue;

    private uint _lastInputTick;
    private int _lastCursorX;
    private int _lastCursorY;
    private int _prevRawCursorX;
    private int _prevRawCursorY;
    private bool _cursorInitialized;
    private bool _sessionLocked;
    private bool _isUserDragging;
    private bool _maintenanceActive;
    private bool _manualBlackoutActive;
    private bool _pauseUntilRestart;
    private DateTime? _manualPauseUntilUtc;
    private nint _hostHwnd;
    private bool _disposed;

    public AppSettings Settings { get; private set; }
    public UsageStatsData UsageStats { get; private set; }
    public IReadOnlyList<DisplayInfo> Displays => _displays;
    public IReadOnlyList<ActivityLogEntry> RecentLog => _recentLog;
    public PowerStatusInfo PowerStatus { get; private set; } = new(false, 100);
    public bool IsPausedManually => _pauseUntilRestart || (_manualPauseUntilUtc.HasValue && DateTime.UtcNow < _manualPauseUntilUtc.Value);
    public DateTime? ManualPauseUntilUtc => _manualPauseUntilUtc;
    public bool IsPausedUntilRestart => _pauseUntilRestart;
    public int TrackedPixelShiftWindows => _pixelShiftService.TrackedWindowCount;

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

        Settings = JsonFileStore.Load(_settingsPath, AppSettings.CreateDefault);
        UsageStats = JsonFileStore.Load(_usageStatsPath, () => new UsageStatsData());

        _lastInputTick = _systemService.GetLastInputTick();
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
        RefreshDisplays();
        AddLog("OledCare protection started.");
        _timer.Start();
        OnTick(this, EventArgs.Empty);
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
        JsonFileStore.SaveAtomic(_settingsPath, Settings);
        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void SaveUsageStats()
    {
        JsonFileStore.SaveAtomic(_usageStatsPath, UsageStats);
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
            RestoreAllHardwareBrightness();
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
        RestoreAllHardwareBrightness();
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
        _pauseUntilRestart = false;
        _manualPauseUntilUtc = null;
        _overlayManager.ClearAllOverlays();
        RestoreAllHardwareBrightness();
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

        DetectUserActivity(nowUtc, fgInfo);

        if (Settings.PauseOnMediaOrCall && (nowUtc - _lastAudioPollUtc).TotalSeconds >= 2.0)
        {
            _lastAudioPollUtc = nowUtc;
            _lastAudioSessions = _audioService.GetActiveAudioSessions();
        }
        else if (!Settings.PauseOnMediaOrCall)
        {
            _lastAudioSessions = [];
        }

        bool displayRequired = Settings.PauseOnMediaOrCall && _systemService.IsDisplayRequired();
        var activeOledDisplays = new List<DisplayInfo>();
        bool anyInputActiveForPixelShift = false;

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
                RestoreHardwareBrightnessIfDimmed(display);
                continue;
            }

            activeOledDisplays.Add(display);

            var (pauseReason, pauseDetail) = EvaluatePauseReason(display, fgInfo, displayRequired);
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
            if (activeProfile.HardwareBacklightDimEnabled &&
                display.HardwareBrightnessSupported &&
                targetStage is IdleStage.Dimmed or IdleStage.Blackout)
            {
                if (!_hardwareDimmedMap.GetValueOrDefault(display.HardwareId))
                {
                    _hardwareDimmedMap[display.HardwareId] = true;
                    int hwTarget = targetStage == IdleStage.Blackout ? 0 : activeProfile.HardwareBacklightDimPercent;
                    _ = _brightnessService.DimDisplayAsync(display, hwTarget);
                }
            }
            else
            {
                RestoreHardwareBrightnessIfDimmed(display);
            }

            // Active-Window Focus Dimming (strictly non-topmost behind activeHwnd)
            bool showFocusDim =
                Settings.FocusDimEnabled &&
                Settings.ProtectionEnabled &&
                !IsPausedManually &&
                !Settings.GameModeEnabled &&
                !_maintenanceActive &&
                !_sessionLocked &&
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
            bool isResting = targetStage == IdleStage.Blackout || _sessionLocked;
            var usageRecord = UsageStats.GetOrCreate(display.HardwareId, display.DisplayTitle);
            if (isResting)
            {
                state.ContinuousRestSeconds += deltaSeconds;
                if (WearCalculator.ShouldAutoResetCycle(state.ContinuousRestSeconds, Settings.RestAutoResetMinutes))
                {
                    if (usageRecord.CurrentCycleActiveMinutes > 0)
                    {
                        usageRecord.ResetCycle(nowUtc);
                        state.RestReminderDue = false;
                        state.SnoozeUntilUtc = null;
                        AddLog($"Auto-reset rest cycle on {display.DisplayTitle}.");
                    }
                }
            }
            else
            {
                state.ContinuousRestSeconds = 0;
                int brightness = Settings.GetNominalBrightness(display);
                usageRecord.AddActiveMinutes(deltaSeconds / 60.0, brightness, DateTime.Now);

                bool due = Settings.RestReminderEnabled &&
                           WearCalculator.IsRestReminderDue(
                               usageRecord.CurrentCycleActiveMinutes,
                               Settings.RestReminderHours,
                               nowUtc,
                               state.SnoozeUntilUtc);

                state.RestReminderDue = due;
                if (due && (!state.LastNotifiedCycleUtc.HasValue || (nowUtc - state.LastNotifiedCycleUtc.Value).TotalMinutes >= 30))
                {
                    state.LastNotifiedCycleUtc = nowUtc;
                    NotificationRequested?.Invoke(
                        "OLED Rest Cycle Recommended",
                        $"{display.DisplayTitle} has been active for {usageRecord.CurrentCycleActiveMinutes / 60.0:0.0}h. Consider resting the display for {Settings.RestAutoResetMinutes} min.");
                }
            }

            if (targetStage == IdleStage.Active &&
                pauseReason == PauseReason.None &&
                state.IdleSeconds >= Settings.PixelShiftIdleThresholdSeconds)
            {
                anyInputActiveForPixelShift = true;
            }
        }

        if (Settings.PixelShiftEnabled &&
            Settings.ProtectionEnabled &&
            !IsPausedManually &&
            !_maintenanceActive &&
            !_sessionLocked &&
            anyInputActiveForPixelShift)
        {
            _pixelShiftService.Tick(activeOledDisplays, Settings, _isUserDragging, nowUtc);
        }

        if ((nowUtc - _lastUsageSaveUtc).TotalSeconds >= 60)
        {
            _lastUsageSaveUtc = nowUtc;
            SaveUsageStats();
        }

        StateUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void DetectUserActivity(DateTime nowUtc, ForegroundWindowInfo fgInfo)
    {
        bool realCursorMoved = false;
        bool rawCursorMoved = false;
        nint cursorMonitor = 0;

        var (cx, cy, validCursor) = _systemService.GetCursorPosition();
        if (validCursor)
        {
            cursorMonitor = _systemService.GetMonitorAtPoint(cx, cy);
            if (!_cursorInitialized)
            {
                _cursorInitialized = true;
                _lastCursorX = cx;
                _lastCursorY = cy;
                _prevRawCursorX = cx;
                _prevRawCursorY = cy;
            }
            else
            {
                rawCursorMoved = cx != _prevRawCursorX || cy != _prevRawCursorY;
                _prevRawCursorX = cx;
                _prevRawCursorY = cy;

                int distSq = (cx - _lastCursorX) * (cx - _lastCursorX) + (cy - _lastCursorY) * (cy - _lastCursorY);
                int deadzone = Math.Max(0, Settings.MouseJitterDeadzonePx);
                if (distSq > deadzone * deadzone)
                {
                    realCursorMoved = true;
                    _lastCursorX = cx;
                    _lastCursorY = cy;
                }
            }
        }

        uint currentTick = _systemService.GetLastInputTick();
        bool inputTickAdvanced = currentTick != _lastInputTick;
        if (inputTickAdvanced)
        {
            _lastInputTick = currentTick;
        }

        bool mouseButtonDown = _systemService.IsAnyMouseButtonDown();
        // Treat sub-deadzone cursor drift without clicks as jitter rather than wake input.
        bool nonJitterInput = inputTickAdvanced && (!rawCursorMoved || mouseButtonDown || !validCursor);
        bool anyActivity = realCursorMoved || nonJitterInput;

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

        nint targetMonitor = realCursorMoved || mouseButtonDown ? cursorMonitor : fgInfo.MonitorHandle;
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

    private (PauseReason Reason, string Detail) EvaluatePauseReason(
        DisplayInfo display,
        ForegroundWindowInfo fgInfo,
        bool displayRequired)
    {
        if (_maintenanceActive)
        {
            return (PauseReason.MaintenanceActive, "Maintenance tool active");
        }

        if (_sessionLocked)
        {
            return (PauseReason.SessionLocked, "Windows session locked");
        }

        if (!Settings.ProtectionEnabled)
        {
            return (PauseReason.GlobalDisabled, "Protection turned off");
        }

        if (IsPausedManually)
        {
            return (PauseReason.ManualPause, _pauseUntilRestart ? "Paused until restart" : "Timed pause");
        }

        if (Settings.GameModeEnabled)
        {
            return (PauseReason.GameMode, "Game Mode active");
        }

        // Check whitelist against foreground app on this display.
        if (fgInfo.MonitorHandle == display.MonitorHandle &&
            !string.IsNullOrWhiteSpace(fgInfo.ProcessName) &&
            ProcessWhitelistMatcher.IsWhitelisted(fgInfo.ProcessName, Settings.ProcessWhitelist))
        {
            return (PauseReason.WhitelistedProcess, $"Whitelisted: {fgInfo.ProcessName}");
        }

        // Check fullscreen app/game on this display.
        if (Settings.PauseOnFullscreen && _systemService.IsFullscreenOnMonitor(display, out string fsApp))
        {
            return (PauseReason.FullscreenApp, string.IsNullOrWhiteSpace(fsApp) ? "Fullscreen app" : $"Fullscreen: {fsApp}");
        }

        // Check active media/call audio mapped to this display, or global ES_DISPLAY_REQUIRED.
        if (Settings.PauseOnMediaOrCall)
        {
            foreach (var session in _lastAudioSessions)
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

    private void RestoreHardwareBrightnessIfDimmed(DisplayInfo display)
    {
        if (_hardwareDimmedMap.Remove(display.HardwareId))
        {
            _ = _brightnessService.RestoreDisplayAsync(display);
        }
    }

    private void RestoreAllHardwareBrightness()
    {
        _hardwareDimmedMap.Clear();
        _brightnessService.RestoreAll();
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
        if (e.Mode == PowerModes.Suspend)
        {
            _lastSuspendUtc = DateTime.UtcNow;
            SaveUsageStats();
        }
        else if (e.Mode == PowerModes.Resume)
        {
            DateTime now = DateTime.UtcNow;
            if (_lastSuspendUtc != DateTime.MinValue)
            {
                double sleepMinutes = (now - _lastSuspendUtc).TotalMinutes;
                if (sleepMinutes >= Settings.RestAutoResetMinutes)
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
            _overlayManager.ClearAllOverlays();
            RestoreAllHardwareBrightness();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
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
        RestoreAllHardwareBrightness();
        _pixelShiftService.RestoreAll();
        SaveUsageStats();
    }
}
