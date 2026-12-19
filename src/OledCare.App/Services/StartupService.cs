using Microsoft.Win32;

namespace OledCare.App.Services;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "OledCare";

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public (bool Success, string Message) SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return (true, "Startup entry removed.");
            }

            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return (false, "Could not resolve executable path.");
            }

            key.SetValue(ValueName, $"\"{exePath}\" --minimized", RegistryValueKind.String);
            return (true, "OledCare will start minimized with Windows.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to update startup setting: {ex.Message}");
        }
    }
}
