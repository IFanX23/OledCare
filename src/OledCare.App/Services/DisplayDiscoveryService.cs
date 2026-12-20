using System.Runtime.InteropServices;
using Microsoft.Win32;
using OledCare.App.Interop;
using OledCare.Core.Logic;
using OledCare.Core.Models;

namespace OledCare.App.Services;

public sealed class DisplayDiscoveryService : IDisposable
{
    internal readonly record struct CcdTargetMetadata(
        string FriendlyName,
        string MonitorDevicePath,
        ushort EdidManufacturerRaw,
        ushort EdidProductCode,
        uint OutputTechnology,
        uint ConnectorInstance,
        double RefreshRateHz);

    internal static CcdTargetMetadata SelectPrimaryTarget(IReadOnlyList<CcdTargetMetadata> targets)
    {
        int bestIndex = 0;
        int bestScore = int.MinValue;
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            bool isInternal = NativeMethods.IsInternalOutputTechnology(t.OutputTechnology);
            string manufacturer = EdidDecoder.DecodeManufacturer(t.EdidManufacturerRaw);
            bool isOled = EdidDecoder.IsLikelyOled(manufacturer, t.FriendlyName, t.MonitorDevicePath, isInternal);

            int score = (isOled ? 4 : 0) +
                        (isInternal ? 2 : 0) +
                        (!string.IsNullOrWhiteSpace(t.FriendlyName) ? 1 : 0);
            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
        }

        return targets[bestIndex];
    }

    private bool _disposed;

    public event EventHandler? DisplaysChanged;

    public DisplayDiscoveryService()
    {
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public IReadOnlyList<DisplayInfo> DiscoverDisplays()
    {
        var ccdByDeviceName = QueryCcdMetadataByDeviceName();
        var displays = new List<DisplayInfo>();

        NativeMethods.MonitorEnumProc callback = (nint hMonitor, nint _, ref NativeMethods.RECT _, nint _) =>
        {
            var mi = new NativeMethods.MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
            };

            if (!NativeMethods.GetMonitorInfoW(hMonitor, ref mi))
            {
                return true;
            }

            string deviceName = mi.szDevice ?? string.Empty;
            bool isPrimary = (mi.dwFlags & 1) != 0; // MONITORINFOF_PRIMARY
            RectInt bounds = mi.rcMonitor.ToRectInt();
            RectInt workArea = mi.rcWork.ToRectInt();

            double dpiScale = 1.0;
            if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 &&
                dpiX > 0)
            {
                dpiScale = dpiX / 96.0;
            }

            ccdByDeviceName.TryGetValue(deviceName, out var ccd);
            string manufacturer = EdidDecoder.DecodeManufacturer(ccd.EdidManufacturerRaw);
            bool isInternal = NativeMethods.IsInternalOutputTechnology(ccd.OutputTechnology);
            string outputTechName = NativeMethods.OutputTechnologyName(ccd.OutputTechnology);

            double refreshHz = ccd.RefreshRateHz;
            if (refreshHz <= 0.1)
            {
                refreshHz = QueryDevModeRefreshRate(deviceName);
            }

            string friendlyName = !string.IsNullOrWhiteSpace(ccd.FriendlyName)
                ? ccd.FriendlyName.Trim()
                : isInternal
                    ? "Internal Display"
                    : $"Display {deviceName.Replace(@"\\.\", "", StringComparison.OrdinalIgnoreCase)}";

            bool likelyOled = EdidDecoder.IsLikelyOled(
                manufacturer,
                friendlyName,
                ccd.MonitorDevicePath,
                isInternal);

            string hardwareId = !string.IsNullOrWhiteSpace(ccd.MonitorDevicePath)
                ? ccd.MonitorDevicePath.Trim()
                : $"{manufacturer}_{ccd.EdidProductCode:X4}_{ccd.OutputTechnology}_{ccd.ConnectorInstance}_{deviceName}";

            displays.Add(new DisplayInfo
            {
                HardwareId = hardwareId,
                DeviceName = deviceName,
                FriendlyName = friendlyName,
                EdidManufacturer = manufacturer,
                EdidProductCode = ccd.EdidProductCode,
                OutputTechnology = outputTechName,
                MonitorDevicePath = ccd.MonitorDevicePath ?? string.Empty,
                IsInternal = isInternal,
                LikelyOled = likelyOled,
                Bounds = bounds,
                WorkArea = workArea,
                RefreshRateHz = refreshHz,
                IsPrimary = isPrimary,
                DpiScale = dpiScale,
                MonitorHandle = hMonitor
            });

            return true;
        };

        NativeMethods.EnumDisplayMonitors(0, 0, callback, 0);

        displays.Sort((a, b) =>
        {
            int primaryCmp = b.IsPrimary.CompareTo(a.IsPrimary);
            return primaryCmp != 0
                ? primaryCmp
                : string.Compare(a.DeviceName, b.DeviceName, StringComparison.OrdinalIgnoreCase);
        });

        return displays;
    }

    private static Dictionary<string, CcdTargetMetadata> QueryCcdMetadataByDeviceName()
    {
        var grouped = new Dictionary<string, List<CcdTargetMetadata>>(StringComparer.OrdinalIgnoreCase);

        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int err = NativeMethods.GetDisplayConfigBufferSizes(
                    NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                    out uint pathCount,
                    out uint modeCount);

                if (err != 0 || pathCount == 0)
                {
                    return [];
                }

                var paths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];

                err = NativeMethods.QueryDisplayConfig(
                    NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                    ref pathCount,
                    paths,
                    ref modeCount,
                    modes,
                    0);

                if (err == NativeMethods.ERROR_INSUFFICIENT_BUFFER)
                {
                    continue;
                }

                if (err != 0)
                {
                    return [];
                }

                for (int i = 0; i < pathCount; i++)
                {
                    var path = paths[i];

                    var sourceName = new NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME
                    {
                        header = new NativeMethods.DISPLAYCONFIG_DEVICE_INFO_HEADER
                        {
                            type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                            size = (uint)Marshal.SizeOf<NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                            adapterId = path.sourceInfo.adapterId,
                            id = path.sourceInfo.id
                        }
                    };

                    if (NativeMethods.DisplayConfigGetDeviceInfo(ref sourceName) != 0 ||
                        string.IsNullOrWhiteSpace(sourceName.viewGdiDeviceName))
                    {
                        continue;
                    }

                    var targetName = new NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME
                    {
                        header = new NativeMethods.DISPLAYCONFIG_DEVICE_INFO_HEADER
                        {
                            type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                            size = (uint)Marshal.SizeOf<NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                            adapterId = path.targetInfo.adapterId,
                            id = path.targetInfo.id
                        }
                    };

                    if (NativeMethods.DisplayConfigGetDeviceInfo(ref targetName) != 0)
                    {
                        continue;
                    }

                    if (!grouped.TryGetValue(sourceName.viewGdiDeviceName, out var list))
                    {
                        list = [];
                        grouped[sourceName.viewGdiDeviceName] = list;
                    }

                    list.Add(new CcdTargetMetadata(
                        targetName.monitorFriendlyDeviceName ?? string.Empty,
                        targetName.monitorDevicePath ?? string.Empty,
                        targetName.edidManufactureId,
                        targetName.edidProductCodeId,
                        targetName.outputTechnology,
                        targetName.connectorInstance,
                        path.targetInfo.refreshRate.ToDouble()));
                }

                break;
            }
        }
        catch
        {
            // Fall back to EnumDisplayMonitors metadata only.
        }

        var map = new Dictionary<string, CcdTargetMetadata>(grouped.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (deviceName, targets) in grouped)
        {
            map[deviceName] = SelectPrimaryTarget(targets);
        }

        return map;
    }

    private static double QueryDevModeRefreshRate(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return 0;
        }

        var dm = new NativeMethods.DEVMODE
        {
            dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODE>()
        };

        return NativeMethods.EnumDisplaySettingsW(deviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref dm)
            ? dm.dmDisplayFrequency
            : 0;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        DisplaysChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }
}
