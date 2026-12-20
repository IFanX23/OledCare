using OledCare.App.Interop;
using OledCare.Core.Logic;
using OledCare.Core.Models;

namespace OledCare.App.Services;

public sealed class PixelShiftService
{
    private sealed class TrackedWindowShift
    {
        public int AppliedDx { get; set; }
        public int AppliedDy { get; set; }
        public RectInt LastShiftedRect { get; set; }
    }

    private static readonly HashSet<string> ExcludedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "ApplicationFrameWindow",
        "NotifyIconOverflowWindow",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd"
    };

    private static readonly HashSet<string> ExcludedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "SearchHost",
        "SearchApp",
        "LockApp",
        "TextInputHost"
    };

    private readonly object _lock = new();
    private readonly Dictionary<nint, TrackedWindowShift> _tracked = [];
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;
    private int _orbitStep;
    private DateTime _lastShiftUtc = DateTime.MinValue;

    public int TrackedWindowCount
    {
        get
        {
            lock (_lock)
            {
                return _tracked.Count;
            }
        }
    }

    internal static (int AppliedDx, int AppliedDy) ComputeActualAppliedDelta(RectInt baseRect, RectInt actualRect) =>
        (actualRect.Left - baseRect.Left, actualRect.Top - baseRect.Top);

    public void Tick(
        IReadOnlyList<DisplayInfo> oledDisplays,
        AppSettings settings,
        bool isUserDragging,
        DateTime nowUtc)
    {
        if (!settings.PixelShiftEnabled || isUserDragging || oledDisplays.Count == 0)
        {
            return;
        }

        int orbitStep;
        int radius;
        lock (_lock)
        {
            int intervalSeconds = Math.Clamp(settings.PixelShiftIntervalSeconds, 30, 3600);
            if ((nowUtc - _lastShiftUtc).TotalSeconds < intervalSeconds)
            {
                return;
            }

            _lastShiftUtc = nowUtc;
            _orbitStep = (_orbitStep + 1) % PixelShiftCalculator.OrbitStepCount;
            orbitStep = _orbitStep;
            radius = Math.Clamp(settings.PixelShiftRadiusPx, 1, 6);
        }

        var oledByHandle = new Dictionary<nint, DisplayInfo>();
        foreach (var d in oledDisplays)
        {
            if (d.MonitorHandle != 0)
            {
                oledByHandle.TryAdd(d.MonitorHandle, d);
            }
        }

        if (oledByHandle.Count == 0)
        {
            return;
        }

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsEligibleStandardWindow(hwnd, settings.ProcessWhitelist, oledByHandle, out var display, out var currentRect))
            {
                return true;
            }

            TrackedWindowShift tracked;
            lock (_lock)
            {
                if (_tracked.TryGetValue(hwnd, out var existing))
                {
                    tracked = existing;
                    // If user moved/resized the window manually, reset baseline instead of fighting them.
                    if (!RectsApproxEqual(currentRect, tracked.LastShiftedRect, 2))
                    {
                        tracked.AppliedDx = 0;
                        tracked.AppliedDy = 0;
                        tracked.LastShiftedRect = currentRect;
                    }
                }
                else
                {
                    tracked = new TrackedWindowShift { LastShiftedRect = currentRect };
                }
            }

            RectInt baseRect = PixelShiftCalculator.ComputeRestoreRect(
                currentRect,
                tracked.AppliedDx,
                tracked.AppliedDy);

            var shift = PixelShiftCalculator.ComputeNextShift(
                currentRect,
                tracked.AppliedDx,
                tracked.AppliedDy,
                orbitStep,
                radius,
                display.WorkArea);

            if (!shift.ShouldMove)
            {
                return true;
            }

            bool moved = NativeMethods.SetWindowPos(
                hwnd,
                0,
                shift.TargetRect.Left,
                shift.TargetRect.Top,
                0,
                0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

            if (moved && NativeMethods.GetWindowRect(hwnd, out var actual))
            {
                RectInt actualRect = actual.ToRectInt();
                var (actualDx, actualDy) = ComputeActualAppliedDelta(baseRect, actualRect);
                lock (_lock)
                {
                    tracked.AppliedDx = actualDx;
                    tracked.AppliedDy = actualDy;
                    tracked.LastShiftedRect = actualRect;
                    _tracked[hwnd] = tracked;
                }
            }

            return true;
        }, 0);

        // Drop closed windows from tracking.
        lock (_lock)
        {
            var stale = _tracked.Keys.Where(h => !NativeMethods.IsWindow(h)).ToList();
            foreach (nint h in stale)
            {
                _tracked.Remove(h);
            }
        }
    }

    public int RestoreAll()
    {
        List<KeyValuePair<nint, TrackedWindowShift>> snapshot;
        lock (_lock)
        {
            if (_tracked.Count == 0)
            {
                return 0;
            }

            snapshot = [.. _tracked];
            _tracked.Clear();
            _orbitStep = 0;
            _lastShiftUtc = DateTime.MinValue;
        }

        int restored = 0;
        foreach (var (hwnd, tracked) in snapshot)
        {
            if (tracked.AppliedDx == 0 && tracked.AppliedDy == 0)
            {
                continue;
            }

            if (!NativeMethods.IsWindow(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
            {
                continue;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var rc))
            {
                continue;
            }

            RectInt current = rc.ToRectInt();
            if (!RectsApproxEqual(current, tracked.LastShiftedRect, 2))
            {
                continue;
            }

            RectInt restoreRect = PixelShiftCalculator.ComputeRestoreRect(
                current,
                tracked.AppliedDx,
                tracked.AppliedDy);

            if (NativeMethods.SetWindowPos(
                    hwnd,
                    0,
                    restoreRect.Left,
                    restoreRect.Top,
                    0,
                    0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE))
            {
                restored++;
            }
        }

        return restored;
    }

    private bool IsEligibleStandardWindow(
        nint hwnd,
        IEnumerable<string> whitelist,
        Dictionary<nint, DisplayInfo> oledByHandle,
        out DisplayInfo display,
        out RectInt currentRect)
    {
        display = null!;
        currentRect = default;

        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == _ownProcessId)
        {
            return false;
        }

        string cls = NativeMethods.GetWindowClassName(hwnd);
        if (ExcludedClasses.Contains(cls))
        {
            return false;
        }

        string procName = SystemActivityService.TryGetProcessName(pid);
        if (ExcludedProcesses.Contains(procName) || ProcessWhitelistMatcher.IsWhitelisted(procName, whitelist))
        {
            return false;
        }

        long exStyle = NativeMethods.GetWindowLongPtrSafe(hwnd, NativeMethods.GWL_EXSTYLE);
        if ((exStyle & (NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW)) != 0)
        {
            return false;
        }

        long style = NativeMethods.GetWindowLongPtrSafe(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_CAPTION) != NativeMethods.WS_CAPTION)
        {
            return false;
        }

        nint hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (!oledByHandle.TryGetValue(hMonitor, out display!))
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var rc))
        {
            return false;
        }

        currentRect = rc.ToRectInt();
        if (currentRect.Width < 180 || currentRect.Height < 120)
        {
            return false;
        }

        // Skip fullscreen or vertically snapped windows.
        if (currentRect.Height >= display.WorkArea.Height - 2 ||
            currentRect.Width >= display.WorkArea.Width - 2)
        {
            return false;
        }

        return true;
    }

    private static bool RectsApproxEqual(RectInt a, RectInt b, int tolerance) =>
        Math.Abs(a.Left - b.Left) <= tolerance &&
        Math.Abs(a.Top - b.Top) <= tolerance &&
        Math.Abs(a.Right - b.Right) <= tolerance &&
        Math.Abs(a.Bottom - b.Bottom) <= tolerance;
}
