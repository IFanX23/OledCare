using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using OledCare.App.Interop;
using OledCare.Core.Models;
using OledCare.Core.Storage;

namespace OledCare.App.Services;

public sealed class StaticUiGuardService
{
    private const string DesktopKeyPath = @"Control Panel\Desktop";
    private const string ColorsKeyPath = @"Control Panel\Colors";
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly string _dataDirectory;
    private readonly string _snapshotPath;
    private readonly string _blackBmpPath;

    public StaticUiGuardService(string? dataDirectory = null)
    {
        _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? JsonFileStore.DefaultDataDirectory
            : dataDirectory;
        _snapshotPath = JsonFileStore.OriginalWindowsStatePath(_dataDirectory);
        _blackBmpPath = JsonFileStore.BlackWallpaperPath(_dataDirectory);
    }

    public string SnapshotPath => _snapshotPath;
    public string BlackWallpaperPath => _blackBmpPath;
    public bool HasSnapshot => File.Exists(_snapshotPath);

    public OriginalWindowsState? LoadSnapshot() =>
        HasSnapshot ? JsonFileStore.Load<OriginalWindowsState?>(_snapshotPath, () => null) : null;

    public OriginalWindowsState ReadCurrentState()
    {
        using var desktopKey = Registry.CurrentUser.OpenSubKey(DesktopKeyPath, writable: false);
        using var colorsKey = Registry.CurrentUser.OpenSubKey(ColorsKeyPath, writable: false);
        using var personalizeKey = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);

        return new OriginalWindowsState
        {
            CapturedUtc = DateTime.UtcNow,
            TaskbarAutoHide = IsTaskbarAutoHideEnabled(),
            DesktopIconsHidden = AreDesktopIconsHidden(),
            WallpaperPath = desktopKey?.GetValue("WallPaper") as string ?? string.Empty,
            WallpaperStyle = desktopKey?.GetValue("WallpaperStyle") as string ?? "10",
            TileWallpaper = desktopKey?.GetValue("TileWallpaper") as string ?? "0",
            BackgroundColorRgb = colorsKey?.GetValue("Background") as string ?? "0 0 0",
            AppsUseLightTheme = ReadRegInt(personalizeKey, "AppsUseLightTheme", 1),
            SystemUsesLightTheme = ReadRegInt(personalizeKey, "SystemUsesLightTheme", 1)
        };
    }

    /// <summary>
    /// Captures the user's original Windows configuration ONCE before any modification.
    /// Never overwrites an existing snapshot file.
    /// </summary>
    public OriginalWindowsState EnsureOriginalSnapshot()
    {
        if (HasSnapshot)
        {
            var existing = LoadSnapshot();
            if (existing is not null)
            {
                return existing;
            }
        }

        var current = ReadCurrentState();
        JsonFileStore.SaveAtomic(_snapshotPath, current);
        return current;
    }

    /// <summary>
    /// Writes an exact 822-byte 16x16 24-bit uncompressed solid #000000 BMP file.
    /// </summary>
    public static void GenerateBlackBmp(string outputPath)
    {
        const int width = 16;
        const int height = 16;
        const int bytesPerPixel = 3;
        const int pixelDataSize = width * height * bytesPerPixel; // 768 bytes (stride 48, 4-byte aligned)
        const int fileHeaderSize = 14;
        const int infoHeaderSize = 40;
        const int totalSize = fileHeaderSize + infoHeaderSize + pixelDataSize; // 822 bytes

        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        byte[] bmp = new byte[totalSize];
        // BITMAPFILEHEADER
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.GetBytes(totalSize).CopyTo(bmp, 2);
        BitConverter.GetBytes(fileHeaderSize + infoHeaderSize).CopyTo(bmp, 10);

        // BITMAPINFOHEADER
        BitConverter.GetBytes(infoHeaderSize).CopyTo(bmp, 14);
        BitConverter.GetBytes(width).CopyTo(bmp, 18);
        BitConverter.GetBytes(height).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);  // biPlanes = 1
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28); // biBitCount = 24
        BitConverter.GetBytes(pixelDataSize).CopyTo(bmp, 34);
        // Remaining bytes (including all RGB pixels) are 0x00 = pure #000000.

        File.WriteAllBytes(outputPath, bmp);
    }

    internal static bool TryParseRgbColorRef(string? rgbText, out uint colorRef)
    {
        colorRef = 0;
        if (string.IsNullOrWhiteSpace(rgbText))
        {
            return false;
        }

        string[] parts = rgbText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 ||
            !byte.TryParse(parts[0], out byte r) ||
            !byte.TryParse(parts[1], out byte g) ||
            !byte.TryParse(parts[2], out byte b))
        {
            return false;
        }

        colorRef = (uint)(r | (g << 8) | (b << 16));
        return true;
    }

    public bool IsTaskbarAutoHideEnabled()
    {
        try
        {
            var abd = new NativeMethods.APPBARDATA
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>(),
                hWnd = NativeMethods.FindWindowW("Shell_TrayWnd", null)
            };
            nuint state = NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref abd);
            return ((int)state & NativeMethods.ABS_AUTOHIDE) != 0;
        }
        catch
        {
            return false;
        }
    }

    public bool AreDesktopIconsHidden()
    {
        nint listView = FindDesktopListView();
        if (listView == 0)
        {
            return false;
        }

        return !NativeMethods.IsWindowVisible(listView);
    }

    public bool IsBlackWallpaperActive()
    {
        using var desktopKey = Registry.CurrentUser.OpenSubKey(DesktopKeyPath, writable: false);
        string current = desktopKey?.GetValue("WallPaper") as string ?? string.Empty;
        return string.Equals(current, _blackBmpPath, StringComparison.OrdinalIgnoreCase);
    }

    public bool IsDarkModeEnabled()
    {
        using var personalizeKey = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);
        return ReadRegInt(personalizeKey, "AppsUseLightTheme", 1) == 0 &&
               ReadRegInt(personalizeKey, "SystemUsesLightTheme", 1) == 0;
    }

    public void SetTaskbarAutoHide(bool enable)
    {
        EnsureOriginalSnapshot();
        ApplyTaskbarAutoHide(enable);
    }

    public void SetDesktopIconsHidden(bool hide)
    {
        EnsureOriginalSnapshot();
        ApplyDesktopIconsHidden(hide);
    }

    public (bool Success, string Message) SetBlackWallpaper(bool enable)
    {
        if (enable)
        {
            EnsureOriginalSnapshot();
            GenerateBlackBmp(_blackBmpPath);
            bool ok = ApplyWallpaper(_blackBmpPath, "0 0 0", "0", "0");
            return (ok, ok ? "Pure #000000 OLED wallpaper applied." : "Failed to apply black wallpaper.");
        }
        else
        {
            var snap = LoadSnapshot();
            if (snap is null)
            {
                return (false, "No original Windows snapshot exists to restore your previous wallpaper. Set your preferred wallpaper in Windows Settings.");
            }

            bool ok = ApplyWallpaper(snap.WallpaperPath, snap.BackgroundColorRgb, snap.WallpaperStyle, snap.TileWallpaper);
            return (ok, ok ? "Original wallpaper restored." : "Failed to restore original wallpaper.");
        }
    }

    public void SetDarkMode(bool enable)
    {
        EnsureOriginalSnapshot();
        if (enable)
        {
            ApplyTheme(0, 0);
            return;
        }

        var snap = LoadSnapshot();
        if (snap is not null && (snap.AppsUseLightTheme != 0 || snap.SystemUsesLightTheme != 0))
        {
            ApplyTheme(snap.AppsUseLightTheme, snap.SystemUsesLightTheme);
        }
        else
        {
            ApplyTheme(1, 1);
        }
    }

    public (bool Success, string Message) RestoreOriginalWindowsState()
    {
        var snap = LoadSnapshot();
        if (snap is null)
        {
            return (false, "No original Windows snapshot exists yet.");
        }

        try
        {
            var failures = new List<string>();
            if (!ApplyTaskbarAutoHide(snap.TaskbarAutoHide)) failures.Add("taskbar auto-hide");
            if (!ApplyDesktopIconsHidden(snap.DesktopIconsHidden)) failures.Add("desktop icons");
            if (!ApplyWallpaper(snap.WallpaperPath, snap.BackgroundColorRgb, snap.WallpaperStyle, snap.TileWallpaper)) failures.Add("wallpaper");
            if (!ApplyTheme(snap.AppsUseLightTheme, snap.SystemUsesLightTheme)) failures.Add("theme");

            if (failures.Count > 0)
            {
                return (false, $"Partial restore: failed to restore {string.Join(", ", failures)}. Snapshot preserved so you can retry.");
            }

            if (File.Exists(_snapshotPath))
            {
                File.Delete(_snapshotPath);
            }

            return (true, "Original Windows settings restored.");
        }
        catch (Exception ex)
        {
            return (false, $"Restore failed: {ex.Message}");
        }
    }

    private static bool ApplyTaskbarAutoHide(bool enable)
    {
        nint trayHwnd = NativeMethods.FindWindowW("Shell_TrayWnd", null);
        if (trayHwnd == 0)
        {
            return false;
        }

        var abd = new NativeMethods.APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>(),
            hWnd = trayHwnd,
            lParam = enable ? NativeMethods.ABS_AUTOHIDE : 0
        };
        return NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETSTATE, ref abd) != 0;
    }

    private static bool ApplyDesktopIconsHidden(bool hide)
    {
        nint shellDefView = FindShellDefView();
        nint listView = shellDefView != 0
            ? NativeMethods.FindWindowExW(shellDefView, 0, "SysListView32", null)
            : 0;

        if (shellDefView == 0 || listView == 0)
        {
            return false;
        }

        bool currentlyHidden = !NativeMethods.IsWindowVisible(listView);
        if (currentlyHidden != hide)
        {
            NativeMethods.SendMessageW(
                shellDefView,
                NativeMethods.WM_COMMAND,
                NativeMethods.TOGGLE_DESKTOP_ICONS_CMD,
                0);
        }

        return true;
    }

    private static bool ApplyWallpaper(string path, string bgColorRgb, string style, string tile)
    {
        using (var colorsKey = Registry.CurrentUser.CreateSubKey(ColorsKeyPath))
        {
            colorsKey.SetValue("Background", string.IsNullOrWhiteSpace(bgColorRgb) ? "0 0 0" : bgColorRgb);
        }

        using (var desktopKey = Registry.CurrentUser.CreateSubKey(DesktopKeyPath))
        {
            desktopKey.SetValue("WallpaperStyle", string.IsNullOrWhiteSpace(style) ? "10" : style);
            desktopKey.SetValue("TileWallpaper", string.IsNullOrWhiteSpace(tile) ? "0" : tile);
        }

        bool ok = NativeMethods.SystemParametersInfoW(
            NativeMethods.SPI_SETDESKWALLPAPER,
            0,
            path ?? string.Empty,
            NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE);

        if (string.IsNullOrWhiteSpace(path))
        {
            uint colorRef = TryParseRgbColorRef(bgColorRgb, out uint parsed) ? parsed : 0u;
            NativeMethods.SetSysColors(1, [NativeMethods.COLOR_DESKTOP], [colorRef]);
        }

        return ok;
    }

    private static bool ApplyTheme(int appsUseLightTheme, int systemUsesLightTheme)
    {
        using (var personalizeKey = Registry.CurrentUser.CreateSubKey(PersonalizeKeyPath))
        {
            personalizeKey.SetValue("AppsUseLightTheme", appsUseLightTheme, RegistryValueKind.DWord);
            personalizeKey.SetValue("SystemUsesLightTheme", systemUsesLightTheme, RegistryValueKind.DWord);
        }

        NativeMethods.SendMessageTimeoutW(
            NativeMethods.HWND_BROADCAST,
            NativeMethods.WM_SETTINGCHANGE,
            0,
            "ImmersiveColorSet",
            NativeMethods.SMTO_ABORTIFHUNG,
            1000,
            out _);
        return true;
    }

    private static nint FindDesktopListView()
    {
        nint shellView = FindShellDefView();
        return shellView != 0 ? NativeMethods.FindWindowExW(shellView, 0, "SysListView32", null) : 0;
    }

    private static nint FindShellDefView()
    {
        nint progman = NativeMethods.FindWindowW("Progman", null);
        nint shellView = progman != 0 ? NativeMethods.FindWindowExW(progman, 0, "SHELLDLL_DefView", null) : 0;
        if (shellView != 0)
        {
            return shellView;
        }

        nint found = 0;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            nint candidate = NativeMethods.FindWindowExW(hwnd, 0, "SHELLDLL_DefView", null);
            if (candidate != 0)
            {
                found = candidate;
                return false;
            }

            return true;
        }, 0);

        return found;
    }

    private static int ReadRegInt(RegistryKey? key, string name, int fallback)
    {
        object? value = key?.GetValue(name);
        return value is int i ? i : fallback;
    }
}
