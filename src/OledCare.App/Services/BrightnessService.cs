using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using OledCare.App.Interop;
using OledCare.Core.Models;

namespace OledCare.App.Services;

public sealed class BrightnessService
{
    private sealed record SavedBrightness(
        bool IsInternalWmi,
        nint MonitorHandle,
        int OriginalPercent,
        uint DdcMin,
        uint DdcMax);

    private readonly object _lock = new();
    private readonly Dictionary<string, SavedBrightness> _savedOriginals =
        new(StringComparer.OrdinalIgnoreCase);

    public async Task ProbeAllDisplaysAsync(IReadOnlyList<DisplayInfo> displays)
    {
        await Task.Run(() =>
        {
            int? wmiBrightness = TryGetWmiInternalBrightness();
            foreach (var display in displays)
            {
                if (display.IsInternal && wmiBrightness.HasValue)
                {
                    display.HardwareBrightnessSupported = true;
                    display.CurrentHardwareBrightness = wmiBrightness.Value;
                    continue;
                }

                if (TryGetDdcBrightness(display.MonitorHandle, out uint min, out uint current, out uint max) &&
                    max > min)
                {
                    int pct = (int)Math.Round((current - min) * 100.0 / (max - min));
                    display.HardwareBrightnessSupported = true;
                    display.CurrentHardwareBrightness = Math.Clamp(pct, 0, 100);
                }
                else
                {
                    display.HardwareBrightnessSupported = false;
                    display.CurrentHardwareBrightness = null;
                }
            }
        }).ConfigureAwait(false);
    }

    public async Task DimDisplayAsync(DisplayInfo display, int targetPercent)
    {
        int clampedTarget = Math.Clamp(targetPercent, 0, 100);
        await Task.Run(() =>
        {
            if (display.IsInternal)
            {
                int? current = TryGetWmiInternalBrightness();
                if (!current.HasValue)
                {
                    return;
                }

                lock (_lock)
                {
                    if (!_savedOriginals.ContainsKey(display.HardwareId))
                    {
                        _savedOriginals[display.HardwareId] = new SavedBrightness(
                            IsInternalWmi: true,
                            display.MonitorHandle,
                            current.Value,
                            0,
                            100);
                    }
                }

                int effectiveTarget = Math.Min(clampedTarget, current.Value);
                if (TrySetWmiInternalBrightness(effectiveTarget))
                {
                    display.CurrentHardwareBrightness = effectiveTarget;
                }
            }
            else
            {
                if (!TryGetDdcBrightness(display.MonitorHandle, out uint min, out uint current, out uint max) ||
                    max <= min)
                {
                    return;
                }

                int currentPct = Math.Clamp((int)Math.Round((current - min) * 100.0 / (max - min)), 0, 100);
                lock (_lock)
                {
                    if (!_savedOriginals.ContainsKey(display.HardwareId))
                    {
                        _savedOriginals[display.HardwareId] = new SavedBrightness(
                            IsInternalWmi: false,
                            display.MonitorHandle,
                            currentPct,
                            min,
                            max);
                    }
                }

                int effectivePct = Math.Min(clampedTarget, currentPct);
                uint rawValue = (uint)Math.Clamp(
                    Math.Round(min + (max - min) * (effectivePct / 100.0)),
                    min,
                    max);
                if (TrySetDdcBrightness(display.MonitorHandle, rawValue))
                {
                    display.CurrentHardwareBrightness = effectivePct;
                }
            }
        }).ConfigureAwait(false);
    }

    public async Task RestoreDisplayAsync(DisplayInfo display)
    {
        SavedBrightness? saved;
        lock (_lock)
        {
            if (!_savedOriginals.Remove(display.HardwareId, out saved))
            {
                return;
            }
        }

        await Task.Run(() =>
        {
            ApplyRestore(saved);
            display.CurrentHardwareBrightness = saved.OriginalPercent;
        }).ConfigureAwait(false);
    }

    public void RestoreAll()
    {
        List<SavedBrightness> toRestore;
        lock (_lock)
        {
            if (_savedOriginals.Count == 0)
            {
                return;
            }

            toRestore = [.. _savedOriginals.Values];
            _savedOriginals.Clear();
        }

        foreach (var saved in toRestore)
        {
            ApplyRestore(saved);
        }
    }

    private static void ApplyRestore(SavedBrightness saved)
    {
        if (saved.IsInternalWmi)
        {
            TrySetWmiInternalBrightness(saved.OriginalPercent);
        }
        else if (saved.DdcMax > saved.DdcMin)
        {
            uint raw = (uint)Math.Clamp(
                Math.Round(saved.DdcMin + (saved.DdcMax - saved.DdcMin) * (saved.OriginalPercent / 100.0)),
                saved.DdcMin,
                saved.DdcMax);
            TrySetDdcBrightness(saved.MonitorHandle, raw);
        }
    }

    private static int? TryGetWmiInternalBrightness()
    {
        object? locator = null;
        object? services = null;
        object? results = null;
        try
        {
            Type? locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is null)
            {
                return null;
            }

            locator = Activator.CreateInstance(locatorType);
            if (locator is null)
            {
                return null;
            }

            services = InvokeMethod(locator, "ConnectServer", ".", @"root\wmi");
            if (services is null)
            {
                return null;
            }

            results = InvokeMethod(services, "ExecQuery", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            if (results is IEnumerable enumerable)
            {
                foreach (object? item in enumerable)
                {
                    if (item is null)
                    {
                        continue;
                    }

                    try
                    {
                        object? val = GetProperty(item, "CurrentBrightness");
                        if (val is not null)
                        {
                            return Math.Clamp(Convert.ToInt32(val), 0, 100);
                        }
                    }
                    finally
                    {
                        CoreAudioInterop.ReleaseCom(item);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException or UnauthorizedAccessException or MissingMemberException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CoreAudioInterop.ReleaseCom(results);
            CoreAudioInterop.ReleaseCom(services);
            CoreAudioInterop.ReleaseCom(locator);
        }

        return null;
    }

    private static bool TrySetWmiInternalBrightness(int percent)
    {
        byte level = (byte)Math.Clamp(percent, 0, 100);
        object? locator = null;
        object? services = null;
        object? results = null;
        try
        {
            Type? locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is null)
            {
                return false;
            }

            locator = Activator.CreateInstance(locatorType);
            if (locator is null)
            {
                return false;
            }

            services = InvokeMethod(locator, "ConnectServer", ".", @"root\wmi");
            if (services is null)
            {
                return false;
            }

            results = InvokeMethod(services, "ExecQuery", "SELECT * FROM WmiMonitorBrightnessMethods");
            if (results is IEnumerable enumerable)
            {
                foreach (object? item in enumerable)
                {
                    if (item is null)
                    {
                        continue;
                    }

                    try
                    {
                        InvokeMethod(item, "WmiSetBrightness", 1u, level);
                        return true;
                    }
                    finally
                    {
                        CoreAudioInterop.ReleaseCom(item);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException or UnauthorizedAccessException or MissingMemberException)
        {
            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            CoreAudioInterop.ReleaseCom(results);
            CoreAudioInterop.ReleaseCom(services);
            CoreAudioInterop.ReleaseCom(locator);
        }

        return false;
    }

    private static bool TryGetDdcBrightness(nint hMonitor, out uint min, out uint current, out uint max)
    {
        min = 0;
        current = 0;
        max = 0;
        if (hMonitor == 0)
        {
            return false;
        }

        try
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            {
                return false;
            }

            var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
            {
                return false;
            }

            try
            {
                return NativeMethods.GetMonitorBrightness(
                    monitors[0].hPhysicalMonitor,
                    out min,
                    out current,
                    out max);
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
            return false;
        }
    }

    private static bool TrySetDdcBrightness(nint hMonitor, uint rawValue)
    {
        if (hMonitor == 0)
        {
            return false;
        }

        try
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            {
                return false;
            }

            var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
            {
                return false;
            }

            try
            {
                return NativeMethods.SetMonitorBrightness(monitors[0].hPhysicalMonitor, rawValue);
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
            return false;
        }
    }

    private static object? InvokeMethod(object target, string methodName, params object[] args) =>
        target.GetType().InvokeMember(
            methodName,
            BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
            null,
            target,
            args);

    private static object? GetProperty(object target, string propertyName) =>
        target.GetType().InvokeMember(
            propertyName,
            BindingFlags.GetProperty | BindingFlags.Public | BindingFlags.Instance,
            null,
            target,
            null);
}
