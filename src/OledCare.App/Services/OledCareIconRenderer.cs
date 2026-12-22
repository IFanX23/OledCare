using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace OledCare.App.Services;

public enum OledCareIconSurface
{
    DarkTaskbar,
    OledBlack,
    LightMode
}

public static class OledCareIconRenderer
{
    public static readonly int[] TrayIconSizes = [16, 20, 24, 32, 48];
    public static readonly int[] AppIconSizes = [16, 20, 24, 32, 48, 64, 128, 256];

    private const string IconsDictionaryComponentUri = "/OledCare;component/Themes/OledCareIcons.xaml";
    private const double CoordinateSpace = 100.0;
    private static readonly object ResourceLock = new();
    private static ResourceDictionary? _cachedDictionary;

    private static ResourceDictionary GetIconsDictionary()
    {
        if (Application.Current?.Resources is { } appResources &&
            appResources.Contains("OledCareOuterRingGeometry"))
        {
            return appResources;
        }

        lock (ResourceLock)
        {
            if (_cachedDictionary is not null)
            {
                return _cachedDictionary;
            }

            var dictionary = (ResourceDictionary)Application.LoadComponent(
                new Uri(IconsDictionaryComponentUri, UriKind.Relative));
            _cachedDictionary = dictionary;
            return dictionary;
        }
    }

    public static (Geometry OuterRing, Geometry Crescent) GetGeometries()
    {
        var dict = GetIconsDictionary();
        var outerRing = (Geometry)dict["OledCareOuterRingGeometry"];
        var crescent = (Geometry)dict["OledCareCrescentGeometry"];
        return (outerRing, crescent);
    }

    public static (Brush Ring, Brush Crescent) GetBrushes(OledCareIconSurface surface, bool isActive)
    {
        var dict = GetIconsDictionary();
        return surface switch
        {
            OledCareIconSurface.OledBlack => (
                (Brush)dict["OledCareOledBlackRingBrush"],
                (Brush)dict[isActive ? "OledCareOledBlackActiveCrescentBrush" : "OledCareOledBlackIdleCrescentBrush"]),
            OledCareIconSurface.LightMode => (
                (Brush)dict["OledCareLightRingBrush"],
                (Brush)dict[isActive ? "OledCareLightActiveCrescentBrush" : "OledCareLightIdleCrescentBrush"]),
            _ => (
                (Brush)dict["OledCareRingBrush"],
                (Brush)dict[isActive ? "OledCareActiveCrescentBrush" : "OledCareIdleCrescentBrush"])
        };
    }

    /// <summary>
    /// Renders the OledCare ring &amp; crescent mark to a PNG-encoded square frame.
    /// Keeps RenderOptions.EdgeMode at default (Unspecified) to preserve smooth anti-aliasing on the tapered crescent tips.
    /// </summary>
    public static byte[] RenderPngFrame(
        OledCareIconSurface surface,
        bool isActive,
        int pixelSize,
        double dpi = 96.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);

        var (outerRing, crescent) = GetGeometries();
        var (ringBrush, crescentBrush) = GetBrushes(surface, isActive);

        double dipSize = pixelSize * 96.0 / dpi;
        double scale = dipSize / CoordinateSpace;

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawGeometry(ringBrush, null, outerRing);
            dc.DrawGeometry(crescentBrush, null, crescent);
            dc.Pop();
        }

        var bitmap = new RenderTargetBitmap(pixelSize, pixelSize, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public static byte[] BuildIcoBytes(
        OledCareIconSurface surface,
        bool isActive,
        IReadOnlyList<int> sizes)
    {
        if (sizes.Count == 0)
        {
            throw new ArgumentException("At least one icon size is required.", nameof(sizes));
        }

        var frames = new List<(int Size, byte[] PngBytes)>(sizes.Count);
        foreach (int size in sizes)
        {
            frames.Add((size, RenderPngFrame(surface, isActive, size, dpi: 96.0)));
        }

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // ICONDIR header (6 bytes)
        writer.Write((ushort)0); // reserved
        writer.Write((ushort)1); // type: 1 = ICO
        writer.Write((ushort)frames.Count);

        int offset = 6 + (16 * frames.Count);
        foreach (var (size, pngBytes) in frames)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0); // color count
            writer.Write((byte)0); // reserved
            writer.Write((ushort)1); // color planes
            writer.Write((ushort)32); // bits per pixel
            writer.Write((uint)pngBytes.Length);
            writer.Write((uint)offset);
            offset += pngBytes.Length;
        }

        foreach (var (_, pngBytes) in frames)
        {
            writer.Write(pngBytes);
        }

        writer.Flush();
        return ms.ToArray();
    }

    public static Drawing.Icon CreateTrayIcon(
        OledCareIconSurface surface,
        bool isActive,
        int preferredSize)
    {
        byte[] icoBytes = BuildIcoBytes(surface, isActive, TrayIconSizes);
        using var ms = new MemoryStream(icoBytes);
        int size = Math.Clamp(preferredSize, 16, 48);
        return new Drawing.Icon(ms, size, size);
    }
}
