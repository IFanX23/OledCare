using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using OledCare.App.Interop;
using OledCare.Core.Models;

namespace OledCare.App.Services;

public sealed class BrightnessService
{
    internal delegate bool TryGetDdcBrightnessFunc(nint hMonitor, out uint min, out uint current, out uint max);

    internal sealed record BrightnessBackend(
        Func<int?> GetWmiBrightness,
        Func<int, bool> SetWmiBrightness,
        TryGetDdcBrightnessFunc GetDdcBrightness,
        Func<nint, uint, bool> SetDdcBrightness);

    private sealed record SavedBrightness(
        bool IsInternalWmi,
        nint MonitorHandle,
        int OriginalPercent,
        uint DdcMin,
        uint DdcMax,
        DisplayInfo? Display);

    private sealed class DisplayBrightnessState
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public long Generation;
        public SavedBrightness? Saved;
    }

    private static readonly BrightnessBackend DefaultBackend = new(
        TryGetWmiInternalBrightness,
        TrySetWmiInternalBrightness,
        TryGetDdcBrightness,
        TrySetDdcBrightness);

    private readonly BrightnessBackend _backend;
    private readonly object _lock = new();
    private readonly Dictionary<string, DisplayBrightnessState> _displayStates =
        new(StringComparer.OrdinalIgnoreCase);

    public BrightnessService() : this(DefaultBackend)
    {
    }

    internal BrightnessService(BrightnessBackend backend)
    {
        _backend = backend;
    }

    public async Task ProbeAllDisplaysAsync(IReadOnlyList<DisplayInfo> displays)
    {
        await Task.Run(() =>
        {
            int? wmiBrightness = _backend.GetWmiBrightness();
            foreach (var display in displays)
            {
                if (display.IsInternal && wmiBrightness.HasValue)
                {
                    display.HardwareBrightnessSupported = true;
                    display.CurrentHardwareBrightness = wmiBrightness.Value;
                    continue;
                }

                if (_backend.GetDdcBrightness(display.MonitorHandle, out uint min, out uint current, out uint max) &&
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

    public async Task RefreshUndimmedBrightnessAsync(IReadOnlyList<DisplayInfo> displays)
    {
        var supported = displays.Where(d => d.HardwareBrightnessSupported).ToList();
        if (supported.Count == 0)
        {
            return;
        }

        await Task.Run(() =>
        {
            bool wmiQueried = false;
            int? cachedWmi = null;

            foreach (var display in supported)
            {
                DisplayBrightnessState state;
                lock (_lock)
                {
                    if (!_displayStates.TryGetValue(display.HardwareId, out state!))
                    {
                        state = new DisplayBrightnessState();
                        _displayStates[display.HardwareId] = state;
                    }

                    if (state.Saved is not null)
                    {
                        continue;
                    }
                }

                if (!state.Gate.Wait(0))
                {
                    continue;
                }

                try
                {
                    lock (_lock)
                    {
                        if (state.Saved is not null)
                        {
                            continue;
                        }
                    }

                    if (display.IsInternal)
                    {
                        if (!wmiQueried)
                        {
                            cachedWmi = _backend.GetWmiBrightness();
                            wmiQueried = true;
                        }

                        if (cachedWmi.HasValue)
                        {
                            display.CurrentHardwareBrightness = Math.Clamp(cachedWmi.Value, 0, 100);
                        }
                    }
                    else if (_backend.GetDdcBrightness(display.MonitorHandle, out uint min, out uint current, out uint max) &&
                             max > min)
                    {
                        int pct = (int)Math.Round((current - min) * 100.0 / (max - min));
                        display.CurrentHardwareBrightness = Math.Clamp(pct, 0, 100);
                    }
                }
                finally
                {
                    state.Gate.Release();
                }
            }
        }).ConfigureAwait(false);
    }

    public async Task DimDisplayAsync(DisplayInfo display, int targetPercent)
    {
        int clampedTarget = Math.Clamp(targetPercent, 0, 100);
        DisplayBrightnessState state;
        long generation;
        lock (_lock)
        {
            if (!_displayStates.TryGetValue(display.HardwareId, out state!))
            {
                state = new DisplayBrightnessState();
                _displayStates[display.HardwareId] = state;
            }

            generation = ++state.Generation;
        }

        await Task.Run(async () =>
        {
            await state.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                ApplyDimCore(state, generation, display, clampedTarget);
            }
            finally
            {
                state.Gate.Release();
            }
        }).ConfigureAwait(false);
    }

    public async Task RestoreDisplayAsync(DisplayInfo display)
    {
        DisplayBrightnessState? state;
        long generation;
        lock (_lock)
        {
            if (!_displayStates.TryGetValue(display.HardwareId, out state))
            {
                return;
            }

            generation = ++state.Generation;
        }

        await Task.Run(async () =>
        {
            await state.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                ApplyRestoreCore(state, generation, display);
            }
            finally
            {
                state.Gate.Release();
            }
        }).ConfigureAwait(false);
    }

    public async Task RestoreAllAsync()
    {
        var targets = CaptureAndAdvanceAllStates();
        if (targets.Count == 0)
        {
            return;
        }

        var tasks = targets.Select(target => Task.Run(async () =>
        {
            await target.State.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                ApplyRestoreCore(target.State, target.Generation, displayOverride: null);
            }
            finally
            {
                target.State.Gate.Release();
            }
        }));

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public void RestoreAll()
    {
        var targets = CaptureAndAdvanceAllStates();
        foreach (var (state, generation) in targets)
        {
            state.Gate.Wait();
            try
            {
                ApplyRestoreCore(state, generation, displayOverride: null);
            }
            finally
            {
                state.Gate.Release();
            }
        }
    }

    private List<(DisplayBrightnessState State, long Generation)> CaptureAndAdvanceAllStates()
    {
        lock (_lock)
        {
            if (_displayStates.Count == 0)
            {
                return [];
            }

            var targets = new List<(DisplayBrightnessState, long)>(_displayStates.Count);
            foreach (var state in _displayStates.Values)
            {
                targets.Add((state, ++state.Generation));
            }

            return targets;
        }
    }

    private bool IsStale(DisplayBrightnessState state, long expectedGeneration)
    {
        lock (_lock)
        {
            return state.Generation != expectedGeneration;
        }
    }

    private void ApplyDimCore(DisplayBrightnessState state, long generation, DisplayInfo display, int clampedTarget)
    {
        SavedBrightness? existing;
        lock (_lock)
        {
            if (state.Generation != generation)
            {
                return;
            }

            existing = state.Saved;
        }

        if (display.IsInternal)
        {
            int originalPercent;
            if (existing is { IsInternalWmi: true })
            {
                originalPercent = existing.OriginalPercent;
            }
            else
            {
                int? current = _backend.GetWmiBrightness();
                if (!current.HasValue || IsStale(state, generation))
                {
                    return;
                }

                originalPercent = current.Value;
            }

            int effectiveTarget = Math.Min(clampedTarget, originalPercent);
            if (IsStale(state, generation))
            {
                return;
            }

            if (_backend.SetWmiBrightness(effectiveTarget))
            {
                // Always record the original after a successful hardware dim so a queued restore can undo it.
                lock (_lock)
                {
                    state.Saved = new SavedBrightness(
                        IsInternalWmi: true,
                        display.MonitorHandle,
                        originalPercent,
                        0,
                        100,
                        display);
                }

                display.CurrentHardwareBrightness = effectiveTarget;
            }
        }
        else
        {
            int originalPercent;
            uint min;
            uint max;
            if (existing is { IsInternalWmi: false } &&
                existing.DdcMax > existing.DdcMin &&
                existing.MonitorHandle == display.MonitorHandle)
            {
                originalPercent = existing.OriginalPercent;
                min = existing.DdcMin;
                max = existing.DdcMax;
            }
            else
            {
                if (!_backend.GetDdcBrightness(display.MonitorHandle, out min, out uint current, out max) ||
                    max <= min ||
                    IsStale(state, generation))
                {
                    return;
                }

                int currentPct = Math.Clamp((int)Math.Round((current - min) * 100.0 / (max - min)), 0, 100);
                originalPercent = existing?.OriginalPercent ?? currentPct;
            }

            int effectivePct = Math.Min(clampedTarget, originalPercent);
            uint rawValue = (uint)Math.Clamp(
                Math.Round(min + (max - min) * (effectivePct / 100.0)),
                min,
                max);
            if (IsStale(state, generation))
            {
                return;
            }

            if (_backend.SetDdcBrightness(display.MonitorHandle, rawValue))
            {
                lock (_lock)
                {
                    state.Saved = new SavedBrightness(
                        IsInternalWmi: false,
                        display.MonitorHandle,
                        originalPercent,
                        min,
                        max,
                        display);
                }

                display.CurrentHardwareBrightness = effectivePct;
            }
        }
    }

    private void ApplyRestoreCore(DisplayBrightnessState state, long generation, DisplayInfo? displayOverride)
    {
        SavedBrightness? saved;
        lock (_lock)
        {
            if (state.Generation != generation)
            {
                return;
            }

            saved = state.Saved;
            if (saved is null)
            {
                return;
            }

            state.Saved = null;
        }

        ApplyRestore(saved);
        DisplayInfo? targetDisplay = displayOverride ?? saved.Display;
        if (targetDisplay is not null)
        {
            targetDisplay.CurrentHardwareBrightness = saved.OriginalPercent;
        }
    }

    private void ApplyRestore(SavedBrightness saved)
    {
        if (saved.IsInternalWmi)
        {
            _backend.SetWmiBrightness(saved.OriginalPercent);
        }
        else if (saved.DdcMax > saved.DdcMin)
        {
            uint raw = (uint)Math.Clamp(
                Math.Round(saved.DdcMin + (saved.DdcMax - saved.DdcMin) * (saved.OriginalPercent / 100.0)),
                saved.DdcMin,
                saved.DdcMax);
            _backend.SetDdcBrightness(saved.MonitorHandle, raw);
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
