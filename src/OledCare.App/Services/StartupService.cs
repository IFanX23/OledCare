using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using OledCare.Core.Logic;
using OledCare.Core.Models;

namespace OledCare.App.Services;

internal interface IStartupRegistryStore
{
    string? ReadRunValue();
    void WriteRunValue(string command);
    void DeleteRunValue();
    byte[]? ReadStartupApprovedValue();
    void WriteStartupApprovedEnabled();
    void DeleteStartupApprovedValue();
}

internal sealed class WindowsStartupRegistryStore : IStartupRegistryStore
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "OledCare";

    // Standard 12-byte Windows StartupApproved header indicating "enabled".
    private static readonly byte[] EnabledHeader = [0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    public string? ReadRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) as string;
    }

    public void WriteRunValue(string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        key.SetValue(ValueName, command, RegistryValueKind.String);
    }

    public void DeleteRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    public byte[]? ReadStartupApprovedValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKeyPath, writable: false);
        return key?.GetValue(ValueName) as byte[];
    }

    public void WriteStartupApprovedEnabled()
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupApprovedRunKeyPath);
        key.SetValue(ValueName, (byte[])EnabledHeader.Clone(), RegistryValueKind.Binary);
    }

    public void DeleteStartupApprovedValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

public sealed record StartupActionResult(bool Success, string Message, StartupStatus Status);

public sealed record StartupReconcileResult(bool SettingsChanged, string? LogMessage, StartupStatus Status);

public sealed class StartupService
{
    private readonly IStartupRegistryStore _store;
    private readonly Func<string?> _currentExePathProvider;
    private readonly Func<string, bool> _fileExists;

    public StartupService()
        : this(new WindowsStartupRegistryStore(), () => Environment.ProcessPath, File.Exists)
    {
    }

    internal StartupService(
        IStartupRegistryStore store,
        Func<string?> currentExePathProvider,
        Func<string, bool> fileExists)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _currentExePathProvider = currentExePathProvider ?? throw new ArgumentNullException(nameof(currentExePathProvider));
        _fileExists = fileExists ?? throw new ArgumentNullException(nameof(fileExists));
    }

    public StartupStatus GetStatus(AppSettings? settings = null)
    {
        bool expectedMinimized = settings?.StartMinimizedWithWindows ?? true;
        int expectedDelay = settings?.StartupDelaySeconds ?? 0;
        string? currentExePath = null;

        try
        {
            currentExePath = _currentExePathProvider();
            string? registeredCommand = _store.ReadRunValue();
            byte[]? approvedRaw = _store.ReadStartupApprovedValue();
            StartupApprovalState approval = StartupCommandLogic.InterpretStartupApproved(approvedRaw);

            string? registeredExe = StartupCommandLogic.ExtractExecutablePath(registeredCommand);
            bool pathExists = false;
            if (!string.IsNullOrWhiteSpace(registeredExe))
            {
                try
                {
                    pathExists = _fileExists(registeredExe);
                }
                catch
                {
                    pathExists = false;
                }
            }

            return StartupCommandLogic.EvaluateStatus(
                registeredCommand,
                currentExePath,
                pathExists,
                approval,
                expectedMinimized,
                expectedDelay);
        }
        catch (Exception ex)
        {
            return new StartupStatus(
                StartupRegistrationState.Unavailable,
                RegisteredCommand: null,
                RegisteredExecutablePath: null,
                CurrentExecutablePath: currentExePath,
                RegisteredPathExists: false,
                ApprovalState: StartupApprovalState.Approved,
                Summary: "Unavailable",
                Detail: $"Could not read Windows startup registry: {ex.Message}");
        }
    }

    public bool IsEnabled() => GetStatus().IsEffectivelyEnabled;

    public (bool Success, string Message) SetEnabled(bool enabled)
    {
        StartupActionResult result = ApplyConfiguration(enabled, startMinimized: true, delaySeconds: 0);
        return (result.Success, result.Message);
    }

    public StartupActionResult ApplyConfiguration(
        bool enabled,
        bool startMinimized,
        int delaySeconds,
        bool clearWindowsDisabledBlock = true)
    {
        int clampedDelay = StartupCommandLogic.ClampDelaySeconds(delaySeconds);

        try
        {
            if (!enabled)
            {
                _store.DeleteRunValue();
                _store.DeleteStartupApprovedValue();
                var disabledStatus = GetStatus(BuildPreviewSettings(startMinimized, clampedDelay));
                return new StartupActionResult(true, "Windows startup entry removed.", disabledStatus);
            }

            string? exePath = _currentExePathProvider();
            if (string.IsNullOrWhiteSpace(exePath))
            {
                var unavailable = GetStatus(BuildPreviewSettings(startMinimized, clampedDelay));
                return new StartupActionResult(false, "Could not resolve executable path.", unavailable);
            }

            string command = StartupCommandLogic.BuildRunCommand(exePath, startMinimized, clampedDelay);
            _store.WriteRunValue(command);

            if (clearWindowsDisabledBlock)
            {
                StartupApprovalState approval = StartupCommandLogic.InterpretStartupApproved(_store.ReadStartupApprovedValue());
                if (approval == StartupApprovalState.DisabledByWindows)
                {
                    _store.WriteStartupApprovedEnabled();
                }
            }

            StartupStatus status = GetStatus(BuildPreviewSettings(startMinimized, clampedDelay));
            string modeLabel = startMinimized ? "minimized to tray" : "opening Dashboard";
            string message = clampedDelay > 0
                ? $"OledCare will start {modeLabel} with Windows ({clampedDelay}s delay)."
                : $"OledCare will start {modeLabel} with Windows.";

            return new StartupActionResult(true, message, status);
        }
        catch (Exception ex)
        {
            StartupStatus current = GetStatus(BuildPreviewSettings(startMinimized, clampedDelay));
            return new StartupActionResult(false, $"Failed to update startup setting: {ex.Message}", current);
        }
    }

    public StartupActionResult RepairPath(bool startMinimized, int delaySeconds)
    {
        StartupActionResult result = ApplyConfiguration(
            enabled: true,
            startMinimized,
            delaySeconds,
            clearWindowsDisabledBlock: false);

        if (!result.Success)
        {
            return result;
        }

        return result with { Message = "Updated Windows startup path to current OledCare location." };
    }

    public StartupReconcileResult ReconcileOnLaunch(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        StartupStatus status = GetStatus(settings);
        bool settingsChanged = false;
        string? logMessage = null;

        switch (status.State)
        {
            case StartupRegistrationState.Active:
                if (!settings.StartWithWindows)
                {
                    settings.StartWithWindows = true;
                    settingsChanged = true;
                }
                if (!settings.StartupPromptDismissed)
                {
                    settings.StartupPromptDismissed = true;
                    settingsChanged = true;
                }
                break;

            case StartupRegistrationState.OptionsOutOfSync:
                if (!settings.StartupPromptDismissed)
                {
                    settings.StartupPromptDismissed = true;
                    settingsChanged = true;
                }
                if (settings.StartWithWindows)
                {
                    StartupActionResult refresh = ApplyConfiguration(
                        enabled: true,
                        settings.StartMinimizedWithWindows,
                        settings.StartupDelaySeconds,
                        clearWindowsDisabledBlock: false);
                    status = refresh.Status;
                    if (!refresh.Success)
                    {
                        logMessage = refresh.Message;
                    }
                }
                break;

            case StartupRegistrationState.PathMismatch:
                if (!settings.StartupPromptDismissed)
                {
                    settings.StartupPromptDismissed = true;
                    settingsChanged = true;
                }
                if (!status.RegisteredPathExists && settings.StartWithWindows)
                {
                    StartupActionResult repair = RepairPath(settings.StartMinimizedWithWindows, settings.StartupDelaySeconds);
                    status = repair.Status;
                    logMessage = repair.Success
                        ? "Updated Windows startup path to current OledCare location."
                        : repair.Message;
                }
                else if (status.RegisteredPathExists)
                {
                    logMessage = $"Windows startup points to another OledCare copy ({status.RegisteredExecutablePath}).";
                }
                break;

            case StartupRegistrationState.DisabledByWindows:
                if (!settings.StartupPromptDismissed)
                {
                    settings.StartupPromptDismissed = true;
                    settingsChanged = true;
                }
                logMessage = "Windows startup is currently disabled in Task Manager / Windows Startup Apps.";
                break;

            case StartupRegistrationState.Disabled:
                if (settings.StartWithWindows)
                {
                    settings.StartWithWindows = false;
                    settingsChanged = true;
                }
                break;
        }

        return new StartupReconcileResult(settingsChanged, logMessage, status);
    }

    public static (bool Success, string Message) OpenWindowsStartupSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
            return (true, "Opened Windows Startup Apps settings.");
        }
        catch (Exception ex)
        {
            return (false, $"Could not open Windows Startup Apps: {ex.Message}");
        }
    }

    private static AppSettings BuildPreviewSettings(bool startMinimized, int delaySeconds) => new()
    {
        StartMinimizedWithWindows = startMinimized,
        StartupDelaySeconds = delaySeconds
    };
}
