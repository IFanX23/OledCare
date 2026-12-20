using System.Diagnostics;
using System.Runtime.InteropServices;
using OledCare.App.Interop;
using OledCare.Core.Models;

namespace OledCare.App.Services;

public sealed record PowerStatusInfo(bool IsOnBattery, int BatteryPercent);

public sealed record ForegroundWindowInfo(
    nint Hwnd,
    nint MonitorHandle,
    uint ProcessId,
    string ProcessName,
    string ClassName,
    bool IsTopmost,
    RectInt Bounds);

public sealed class SystemActivityService
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "Xaml_WindowedPopupClass",
        "Shell_InputSwitchTopLevelWindow"
    };

    private static readonly int[] MouseButtonVks =
    [
        NativeMethods.VK_LBUTTON,
        NativeMethods.VK_RBUTTON,
        NativeMethods.VK_MBUTTON,
        NativeMethods.VK_XBUTTON1,
        NativeMethods.VK_XBUTTON2
    ];

    private static readonly HashSet<string> ShellProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "SearchHost",
        "SearchApp",
        "LockApp",
        "TextInputHost"
    };

    private readonly uint _ownProcessId = (uint)Environment.ProcessId;

    public PowerStatusInfo GetPowerStatus()
    {
        try
        {
            if (NativeMethods.GetSystemPowerStatus(out var status))
            {
                bool onBattery = status.ACLineStatus == 0;
                int percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : 100;
                return new PowerStatusInfo(onBattery, percent);
            }
        }
        catch
        {
            // Ignore and report AC.
        }

        return new PowerStatusInfo(false, 100);
    }

    public bool IsDisplayRequired()
    {
        try
        {
            int status = NativeMethods.CallNtPowerInformation(
                NativeMethods.SystemExecutionState,
                0,
                0,
                out uint executionState,
                sizeof(uint));

            return status == 0 && (executionState & NativeMethods.ES_DISPLAY_REQUIRED) != 0;
        }
        catch
        {
            return false;
        }
    }

    public bool IsDesktopAccessible()
    {
        nint desktop = 0;
        try
        {
            desktop = NativeMethods.OpenInputDesktop(0, false, NativeMethods.DESKTOP_READOBJECTS);
            return desktop != 0;
        }
        catch
        {
            return true;
        }
        finally
        {
            if (desktop != 0)
            {
                NativeMethods.CloseDesktop(desktop);
            }
        }
    }

    public uint GetLastInputTick()
    {
        var lii = new NativeMethods.LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.LASTINPUTINFO>()
        };
        return NativeMethods.GetLastInputInfo(ref lii) ? lii.dwTime : 0;
    }

    public (int X, int Y, bool Valid) GetCursorPosition()
    {
        if (NativeMethods.GetCursorPos(out var pt))
        {
            return (pt.X, pt.Y, true);
        }

        return (0, 0, false);
    }

    public bool IsAnyMouseButtonDown()
    {
        foreach (int vk in MouseButtonVks)
        {
            if ((NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                return true;
            }
        }

        return false;
    }

    public (bool MouseButtonActivity, bool KeyboardActivity) PollNonCursorInputActivity()
    {
        // Drain every VK's transition bit (0x0001) without early exit so fast clicks/keys are never missed or deferred.
        bool mouseActivity = false;
        foreach (int vk in MouseButtonVks)
        {
            if ((NativeMethods.GetAsyncKeyState(vk) & 0x8001) != 0)
            {
                mouseActivity = true;
            }
        }

        bool keyActivity = false;
        for (int vk = 0x08; vk <= 0xFE; vk++)
        {
            if ((NativeMethods.GetAsyncKeyState(vk) & 0x8001) != 0)
            {
                keyActivity = true;
            }
        }

        return (mouseActivity, keyActivity);
    }

    public void ResetKeyInputLatches()
    {
        _ = PollNonCursorInputActivity();
    }

    public nint GetMonitorAtPoint(int x, int y) =>
        NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = x, Y = y }, NativeMethods.MONITOR_DEFAULTTONEAREST);

    public ForegroundWindowInfo GetForegroundWindowInfo()
    {
        nint hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == 0)
        {
            return new ForegroundWindowInfo(0, 0, 0, string.Empty, string.Empty, false, default);
        }

        nint hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        string procName = TryGetProcessName(pid);
        string className = NativeMethods.GetWindowClassName(hwnd);
        long exStyle = NativeMethods.GetWindowLongPtrSafe(hwnd, NativeMethods.GWL_EXSTYLE);
        bool isTopmost = (exStyle & NativeMethods.WS_EX_TOPMOST) != 0;
        RectInt bounds = NativeMethods.GetWindowRect(hwnd, out var rc) ? rc.ToRectInt() : default;

        return new ForegroundWindowInfo(hwnd, hMonitor, pid, procName, className, isTopmost, bounds);
    }

    public bool IsShellOrSelfWindow(ForegroundWindowInfo info)
    {
        if (info.Hwnd == 0)
        {
            return true;
        }

        if (info.ProcessId == _ownProcessId)
        {
            return true;
        }

        if (ShellClasses.Contains(info.ClassName))
        {
            return true;
        }

        if (ShellProcessNames.Contains(info.ProcessName))
        {
            return true;
        }

        return false;
    }

    internal static bool IsFullscreenWindowCandidate(
        RectInt windowBounds,
        RectInt monitorBounds,
        long style,
        bool isZoomed,
        string className)
    {
        if (isZoomed)
        {
            return false;
        }

        const int tolerance = 2;
        bool coversFullMonitor =
            windowBounds.Left <= monitorBounds.Left + tolerance &&
            windowBounds.Top <= monitorBounds.Top + tolerance &&
            windowBounds.Right >= monitorBounds.Right - tolerance &&
            windowBounds.Bottom >= monitorBounds.Bottom - tolerance;

        if (!coversFullMonitor)
        {
            return false;
        }

        bool hasCaption = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
        bool hasThickFrame = (style & NativeMethods.WS_THICKFRAME) != 0;
        bool isAppFrame = string.Equals(className, "ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase);
        return !hasCaption || (isAppFrame && !hasThickFrame);
    }

    internal static bool IsOccludingNormalWindow(RectInt windowBounds, long exStyle) =>
        (exStyle & (NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE)) == 0 &&
        windowBounds.Width >= 180 &&
        windowBounds.Height >= 120;

    public bool IsFullscreenOnMonitor(DisplayInfo display, out string appName)
    {
        appName = string.Empty;
        string foundName = string.Empty;
        bool isFullscreen = false;

        // Check Shell notification state for the foreground monitor (D3D exclusive / presentation mode).
        try
        {
            nint fg = NativeMethods.GetForegroundWindow();
            if (fg != 0)
            {
                nint fgMonitor = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
                NativeMethods.GetWindowThreadProcessId(fg, out uint fgPid);
                if (fgMonitor == display.MonitorHandle &&
                    fgPid != _ownProcessId &&
                    NativeMethods.SHQueryUserNotificationState(out int quns) == 0 &&
                    quns is NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN or NativeMethods.QUNS_PRESENTATION_MODE)
                {
                    string cls = NativeMethods.GetWindowClassName(fg);
                    if (!ShellClasses.Contains(cls))
                    {
                        appName = TryGetProcessName(fgPid);
                        return true;
                    }
                }
            }
        }
        catch
        {
            // Fall through to window-bounds inspection.
        }

        RectInt targetBounds = display.Bounds;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownProcessId)
            {
                return true;
            }

            long exStyle = NativeMethods.GetWindowLongPtrSafe(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
            {
                return true;
            }

            nint winMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (winMonitor != display.MonitorHandle)
            {
                return true;
            }

            if (NativeMethods.IsWindowCloaked(hwnd))
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var rc))
            {
                return true;
            }

            RectInt bounds = rc.ToRectInt();
            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (ShellClasses.Contains(cls))
            {
                return true;
            }

            bool isZoomed = NativeMethods.IsZoomed(hwnd);
            long style = NativeMethods.GetWindowLongPtrSafe(hwnd, NativeMethods.GWL_STYLE);

            if (IsFullscreenWindowCandidate(bounds, targetBounds, style, isZoomed, cls))
            {
                string procName = TryGetProcessName(pid);
                if (ShellProcessNames.Contains(procName))
                {
                    return true;
                }

                isFullscreen = true;
                foundName = procName;
                return false;
            }

            if (IsOccludingNormalWindow(bounds, exStyle))
            {
                // EnumWindows walks top-to-bottom Z-order; a normal app window occludes lower candidates.
                return false;
            }

            return true;
        }, 0);

        appName = foundName;
        return isFullscreen;
    }

    public IReadOnlyList<string> GetVisibleWindowProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsWindowCloaked(hwnd))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownProcessId)
            {
                return true;
            }

            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (ShellClasses.Contains(cls))
            {
                return true;
            }

            long exStyle = NativeMethods.GetWindowLongPtrSafe(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var rc) ||
                rc.Right - rc.Left < 100 ||
                rc.Bottom - rc.Top < 80)
            {
                return true;
            }

            string proc = TryGetProcessName(pid);
            if (!string.IsNullOrWhiteSpace(proc) &&
                !ShellProcessNames.Contains(proc) &&
                !string.Equals(proc, "explorer", StringComparison.OrdinalIgnoreCase))
            {
                names.Add(proc);
            }

            return true;
        }, 0);

        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void TriggerHardwareDisplayOff(nint hostHwnd)
    {
        if (hostHwnd == 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(350).ConfigureAwait(false);
            NativeMethods.PostMessageW(
                hostHwnd,
                NativeMethods.WM_SYSCOMMAND,
                NativeMethods.SC_MONITORPOWER,
                NativeMethods.MONITOR_OFF);
        });
    }

    public static string TryGetProcessName(uint pid)
    {
        if (pid == 0)
        {
            return string.Empty;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }
}
