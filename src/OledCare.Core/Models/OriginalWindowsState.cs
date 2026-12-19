namespace OledCare.Core.Models;

public sealed class OriginalWindowsState
{
    public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
    public bool TaskbarAutoHide { get; set; }
    public bool DesktopIconsHidden { get; set; }
    public string WallpaperPath { get; set; } = string.Empty;
    public string BackgroundColorRgb { get; set; } = "0 0 0";
    public string WallpaperStyle { get; set; } = "10";
    public string TileWallpaper { get; set; } = "0";
    public int AppsUseLightTheme { get; set; } = 1;
    public int SystemUsesLightTheme { get; set; } = 1;
}
