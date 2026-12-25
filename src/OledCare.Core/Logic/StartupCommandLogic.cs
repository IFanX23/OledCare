using System.IO;

namespace OledCare.Core.Logic;

public enum StartupRegistrationState
{
    Disabled = 0,
    Active = 1,
    OptionsOutOfSync = 2,
    PathMismatch = 3,
    DisabledByWindows = 4,
    Unavailable = 5
}

public enum StartupApprovalState
{
    Approved = 0,
    DisabledByWindows = 1
}

public sealed record StartupLaunchOptions(
    bool IsAutoStart,
    bool StartMinimized,
    int DelaySeconds,
    bool SmokeTestMode);

public sealed record StartupStatus(
    StartupRegistrationState State,
    string? RegisteredCommand,
    string? RegisteredExecutablePath,
    string? CurrentExecutablePath,
    bool RegisteredPathExists,
    StartupApprovalState ApprovalState,
    string Summary,
    string Detail)
{
    public bool IsEffectivelyEnabled =>
        State is StartupRegistrationState.Active or StartupRegistrationState.OptionsOutOfSync;

    public bool HasRegistryEntry => !string.IsNullOrWhiteSpace(RegisteredCommand);
}

public static class StartupCommandLogic
{
    public const int MinDelaySeconds = 0;
    public const int MaxDelaySeconds = 120;

    public const string AutoStartArg = "--autostart";
    public const string MinimizedArg = "--minimized";
    public const string DelayArg = "--delay";
    public const string SmokeTestArg = "--smoke-test";

    public static int ClampDelaySeconds(int seconds) =>
        Math.Clamp(seconds, MinDelaySeconds, MaxDelaySeconds);

    public static string BuildRunCommand(string exePath, bool startMinimized, int delaySeconds)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new ArgumentException("Executable path cannot be empty.", nameof(exePath));
        }

        string trimmed = exePath.Trim();
        int clampedDelay = ClampDelaySeconds(delaySeconds);

        var command = $"\"{trimmed}\" {AutoStartArg}";
        if (startMinimized)
        {
            command += $" {MinimizedArg}";
        }

        if (clampedDelay > 0)
        {
            command += $" {DelayArg} {clampedDelay}";
        }

        return command;
    }

    public static StartupLaunchOptions ParseLaunchArguments(IReadOnlyList<string>? args)
    {
        if (args is null || args.Count == 0)
        {
            return new StartupLaunchOptions(false, false, 0, false);
        }

        bool isAutoStart = false;
        bool startMinimized = false;
        bool smokeTestMode = false;
        int delaySeconds = 0;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i]?.Trim() ?? string.Empty;
            if (arg.Length == 0)
            {
                continue;
            }

            if (string.Equals(arg, AutoStartArg, StringComparison.OrdinalIgnoreCase))
            {
                isAutoStart = true;
            }
            else if (string.Equals(arg, MinimizedArg, StringComparison.OrdinalIgnoreCase))
            {
                startMinimized = true;
            }
            else if (string.Equals(arg, SmokeTestArg, StringComparison.OrdinalIgnoreCase))
            {
                smokeTestMode = true;
            }
            else if (string.Equals(arg, DelayArg, StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Count && int.TryParse(args[i + 1], out int parsed))
                {
                    delaySeconds = parsed > 0 ? ClampDelaySeconds(parsed) : 0;
                    i++;
                }
            }
            else if (arg.StartsWith($"{DelayArg}=", StringComparison.OrdinalIgnoreCase))
            {
                string valuePart = arg[(DelayArg.Length + 1)..];
                if (int.TryParse(valuePart, out int parsed))
                {
                    delaySeconds = parsed > 0 ? ClampDelaySeconds(parsed) : 0;
                }
            }
        }

        if (smokeTestMode)
        {
            delaySeconds = 0;
        }

        return new StartupLaunchOptions(isAutoStart, startMinimized, delaySeconds, smokeTestMode);
    }

    public static string? ExtractExecutablePath(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        string trimmed = commandLine.Trim();
        if (trimmed.StartsWith('"'))
        {
            int closingQuote = trimmed.IndexOf('"', 1);
            string inner = closingQuote > 1 ? trimmed[1..closingQuote] : trimmed[1..];
            string cleaned = inner.Trim();
            return cleaned.Length > 0 ? cleaned : null;
        }

        // Handle unquoted paths that may contain spaces before ".exe".
        int searchIndex = 0;
        while (searchIndex < trimmed.Length)
        {
            int exeIndex = trimmed.IndexOf(".exe", searchIndex, StringComparison.OrdinalIgnoreCase);
            if (exeIndex < 0)
            {
                break;
            }

            int afterExe = exeIndex + 4;
            if (afterExe == trimmed.Length || char.IsWhiteSpace(trimmed[afterExe]))
            {
                return trimmed[..afterExe].Trim();
            }

            searchIndex = afterExe;
        }

        int firstWhitespace = -1;
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (char.IsWhiteSpace(trimmed[i]))
            {
                firstWhitespace = i;
                break;
            }
        }

        return firstWhitespace > 0 ? trimmed[..firstWhitespace] : trimmed;
    }

    public static bool AreSameExecutablePath(string? pathA, string? pathB)
    {
        if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB))
        {
            return false;
        }

        string normA = NormalizePath(pathA);
        string normB = NormalizePath(pathB);
        return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
    }

    public static StartupApprovalState InterpretStartupApproved(byte[]? rawBytes)
    {
        if (rawBytes is { Length: >= 1 } && (rawBytes[0] & 0x01) != 0)
        {
            return StartupApprovalState.DisabledByWindows;
        }

        return StartupApprovalState.Approved;
    }

    public static StartupStatus EvaluateStatus(
        string? registeredCommand,
        string? currentExePath,
        bool registeredPathExists,
        StartupApprovalState approvalState,
        bool expectedStartMinimized,
        int expectedDelaySeconds)
    {
        if (string.IsNullOrWhiteSpace(registeredCommand))
        {
            return new StartupStatus(
                StartupRegistrationState.Disabled,
                RegisteredCommand: null,
                RegisteredExecutablePath: null,
                CurrentExecutablePath: currentExePath,
                RegisteredPathExists: false,
                ApprovalState: approvalState,
                Summary: "Disabled",
                Detail: "OledCare will not start automatically when you sign in to Windows.");
        }

        string trimmedCommand = registeredCommand.Trim();
        string? registeredExe = ExtractExecutablePath(trimmedCommand);

        if (approvalState == StartupApprovalState.DisabledByWindows)
        {
            return new StartupStatus(
                StartupRegistrationState.DisabledByWindows,
                RegisteredCommand: trimmedCommand,
                RegisteredExecutablePath: registeredExe,
                CurrentExecutablePath: currentExePath,
                RegisteredPathExists: registeredPathExists,
                ApprovalState: approvalState,
                Summary: "Disabled in Windows",
                Detail: "Windows Task Manager / Startup Apps is currently blocking OledCare from launching at sign-in.");
        }

        if (string.IsNullOrWhiteSpace(currentExePath))
        {
            return new StartupStatus(
                StartupRegistrationState.Unavailable,
                RegisteredCommand: trimmedCommand,
                RegisteredExecutablePath: registeredExe,
                CurrentExecutablePath: null,
                RegisteredPathExists: registeredPathExists,
                ApprovalState: approvalState,
                Summary: "Unavailable",
                Detail: "Could not resolve the current OledCare executable path.");
        }

        if (!AreSameExecutablePath(registeredExe, currentExePath))
        {
            string mismatchDetail = registeredPathExists
                ? $"Startup points to another copy of OledCare: {registeredExe}"
                : $"Startup points to a missing/moved file: {registeredExe}";

            return new StartupStatus(
                StartupRegistrationState.PathMismatch,
                RegisteredCommand: trimmedCommand,
                RegisteredExecutablePath: registeredExe,
                CurrentExecutablePath: currentExePath,
                RegisteredPathExists: registeredPathExists,
                ApprovalState: approvalState,
                Summary: "Path Mismatch",
                Detail: mismatchDetail);
        }

        string expectedCommand = BuildRunCommand(currentExePath, expectedStartMinimized, expectedDelaySeconds);
        if (!string.Equals(trimmedCommand, expectedCommand, StringComparison.OrdinalIgnoreCase))
        {
            return new StartupStatus(
                StartupRegistrationState.OptionsOutOfSync,
                RegisteredCommand: trimmedCommand,
                RegisteredExecutablePath: registeredExe,
                CurrentExecutablePath: currentExePath,
                RegisteredPathExists: registeredPathExists,
                ApprovalState: approvalState,
                Summary: "Active",
                Detail: "Startup is enabled; launch arguments will be refreshed to match your current options.");
        }

        int clampedDelay = ClampDelaySeconds(expectedDelaySeconds);
        string activeDetail = expectedStartMinimized
            ? clampedDelay > 0
                ? $"Starts minimized to tray after {clampedDelay}s delay."
                : "Starts minimized to tray on Windows sign-in."
            : clampedDelay > 0
                ? $"Opens Dashboard after {clampedDelay}s delay."
                : "Opens Dashboard on Windows sign-in.";

        return new StartupStatus(
            StartupRegistrationState.Active,
            RegisteredCommand: trimmedCommand,
            RegisteredExecutablePath: registeredExe,
            CurrentExecutablePath: currentExePath,
            RegisteredPathExists: registeredPathExists,
            ApprovalState: approvalState,
            Summary: "Active",
            Detail: activeDetail);
    }

    private static string NormalizePath(string rawPath)
    {
        string trimmed = rawPath.Trim();
        try
        {
            return Path.GetFullPath(trimmed).TrimEnd('\\', '/');
        }
        catch
        {
            return trimmed.TrimEnd('\\', '/');
        }
    }
}
