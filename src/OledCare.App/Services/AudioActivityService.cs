using System.Diagnostics;
using OledCare.App.Interop;

namespace OledCare.App.Services;

public sealed record ActiveAudioSession(uint ProcessId, string ProcessName, float PeakLevel, HashSet<nint> MonitorHandles);

public sealed class AudioActivityService
{
    public const float ActivePeakThreshold = 0.001f;

    public IReadOnlyList<ActiveAudioSession> GetActiveAudioSessions()
    {
        var activeByPid = new Dictionary<uint, (string Name, float Peak)>();
        object? enumeratorObj = null;
        CoreAudioInterop.IMMDeviceCollection? collection = null;

        try
        {
            enumeratorObj = new CoreAudioInterop.MMDeviceEnumerator();
            if (enumeratorObj is not CoreAudioInterop.IMMDeviceEnumerator enumerator)
            {
                return [];
            }

            int hr = enumerator.EnumAudioEndpoints(
                CoreAudioInterop.ERender,
                CoreAudioInterop.DeviceStateActive,
                out collection);

            if (hr != 0 || collection is null)
            {
                return [];
            }

            if (collection.GetCount(out uint deviceCount) != 0)
            {
                return [];
            }

            for (uint d = 0; d < deviceCount; d++)
            {
                CoreAudioInterop.IMMDevice? device = null;
                object? mgrObj = null;
                CoreAudioInterop.IAudioSessionEnumerator? sessionEnum = null;
                try
                {
                    if (collection.Item(d, out device) != 0 || device is null)
                    {
                        continue;
                    }

                    Guid iid = CoreAudioInterop.IidAudioSessionManager2;
                    if (device.Activate(ref iid, CoreAudioInterop.ClsctxAll, 0, out mgrObj) != 0 ||
                        mgrObj is not CoreAudioInterop.IAudioSessionManager2 sessionManager)
                    {
                        continue;
                    }

                    if (sessionManager.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum is null)
                    {
                        continue;
                    }

                    if (sessionEnum.GetCount(out int sessionCount) != 0)
                    {
                        continue;
                    }

                    for (int s = 0; s < sessionCount; s++)
                    {
                        CoreAudioInterop.IAudioSessionControl? control = null;
                        try
                        {
                            if (sessionEnum.GetSession(s, out control) != 0 || control is null)
                            {
                                continue;
                            }

                            if (control.GetState(out int state) != 0 ||
                                state != CoreAudioInterop.AudioSessionStateActive)
                            {
                                continue;
                            }

                            if (control is not CoreAudioInterop.IAudioSessionControl2 control2)
                            {
                                continue;
                            }

                            // S_OK (0) means system sounds session — skip it.
                            if (control2.IsSystemSoundsSession() == 0)
                            {
                                continue;
                            }

                            if (control is not CoreAudioInterop.IAudioMeterInformation meter)
                            {
                                continue;
                            }

                            if (meter.GetPeakValue(out float peak) != 0 || peak <= ActivePeakThreshold)
                            {
                                continue;
                            }

                            if (control2.GetProcessId(out uint pid) != 0 || pid == 0)
                            {
                                continue;
                            }

                            if (!activeByPid.TryGetValue(pid, out var existing) || peak > existing.Peak)
                            {
                                string name = TryGetProcessName(pid);
                                activeByPid[pid] = (name, peak);
                            }
                        }
                        catch
                        {
                            // Skip inaccessible/stale audio session.
                        }
                        finally
                        {
                            CoreAudioInterop.ReleaseCom(control);
                        }
                    }
                }
                catch
                {
                    // Skip unavailable audio endpoint.
                }
                finally
                {
                    CoreAudioInterop.ReleaseCom(sessionEnum);
                    CoreAudioInterop.ReleaseCom(mgrObj);
                    CoreAudioInterop.ReleaseCom(device);
                }
            }
        }
        catch
        {
            return [];
        }
        finally
        {
            CoreAudioInterop.ReleaseCom(collection);
            CoreAudioInterop.ReleaseCom(enumeratorObj);
        }

        if (activeByPid.Count == 0)
        {
            return [];
        }

        var monitorsByPid = MapPidsToMonitors(activeByPid.Keys);
        var result = new List<ActiveAudioSession>(activeByPid.Count);
        foreach (var (pid, info) in activeByPid)
        {
            monitorsByPid.TryGetValue(pid, out var monitors);
            result.Add(new ActiveAudioSession(pid, info.Name, info.Peak, monitors ?? []));
        }

        return result;
    }

    private static Dictionary<uint, HashSet<nint>> MapPidsToMonitors(IEnumerable<uint> pids)
    {
        var targets = new HashSet<uint>(pids);
        var map = new Dictionary<uint, HashSet<nint>>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsWindowCloaked(hwnd))
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var rect) ||
                rect.Right - rect.Left < 80 ||
                rect.Bottom - rect.Top < 80)
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (targets.Contains(pid))
            {
                AddMonitorMapping(map, pid, hwnd);
                return true;
            }

            // UWP Store apps render inside ApplicationFrameHost; match the child CoreWindow PID.
            if (string.Equals(NativeMethods.GetWindowClassName(hwnd), "ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase))
            {
                NativeMethods.EnumChildWindows(hwnd, (childHwnd, _) =>
                {
                    if (string.Equals(NativeMethods.GetWindowClassName(childHwnd), "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase))
                    {
                        NativeMethods.GetWindowThreadProcessId(childHwnd, out uint childPid);
                        if (childPid != 0 && childPid != pid && targets.Contains(childPid))
                        {
                            AddMonitorMapping(map, childPid, hwnd);
                            return false;
                        }
                    }

                    return true;
                }, 0);
            }

            return true;
        }, 0);

        return map;
    }

    private static void AddMonitorMapping(Dictionary<uint, HashSet<nint>> map, uint pid, nint hwnd)
    {
        nint hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (hMonitor == 0)
        {
            return;
        }

        if (!map.TryGetValue(pid, out var set))
        {
            set = [];
            map[pid] = set;
        }

        set.Add(hMonitor);
    }

    private static string TryGetProcessName(uint pid)
    {
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return $"PID {pid}";
        }
    }
}
