namespace OledCare.Core.Models;

public readonly record struct RectInt(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(int x, int y) =>
        x >= Left && x < Right && y >= Top && y < Bottom;

    public RectInt Offset(int dx, int dy) =>
        new(Left + dx, Top + dy, Right + dx, Bottom + dy);

    public override string ToString() =>
        $"{{X={Left}, Y={Top}, W={Width}, H={Height}}}";
}

public sealed class DisplayInfo
{
    public string HardwareId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string EdidManufacturer { get; set; } = "UNK";
    public ushort EdidProductCode { get; set; }
    public string OutputTechnology { get; set; } = "Unknown";
    public string MonitorDevicePath { get; set; } = string.Empty;
    public bool IsInternal { get; set; }
    public bool LikelyOled { get; set; }
    public RectInt Bounds { get; set; }
    public RectInt WorkArea { get; set; }
    public double RefreshRateHz { get; set; }
    public bool IsPrimary { get; set; }
    public double DpiScale { get; set; } = 1.0;
    public nint MonitorHandle { get; set; }
    public bool HardwareBrightnessSupported { get; set; }
    public int? CurrentHardwareBrightness { get; set; }

    public string DisplayTitle =>
        string.IsNullOrWhiteSpace(FriendlyName) ? DeviceName : FriendlyName;

    public string ResolutionSummary =>
        $"{Bounds.Width}x{Bounds.Height} @ {(RefreshRateHz > 0 ? Math.Round(RefreshRateHz) : 60):0}Hz";
}
