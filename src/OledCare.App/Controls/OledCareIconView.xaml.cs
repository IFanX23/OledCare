using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OledCare.App.Services;

namespace OledCare.App.Controls;

public partial class OledCareIconView : UserControl
{
    public static readonly DependencyProperty IsProtectionActiveProperty =
        DependencyProperty.Register(
            nameof(IsProtectionActive),
            typeof(bool),
            typeof(OledCareIconView),
            new PropertyMetadata(true));

    public static readonly DependencyProperty SurfaceProperty =
        DependencyProperty.Register(
            nameof(Surface),
            typeof(OledCareIconSurface),
            typeof(OledCareIconView),
            new PropertyMetadata(OledCareIconSurface.DarkTaskbar, OnSurfaceChanged));

    public OledCareIconView()
    {
        InitializeComponent();
        ApplySurfaceBrushes(Surface);
    }

    public bool IsProtectionActive
    {
        get => (bool)GetValue(IsProtectionActiveProperty);
        set => SetValue(IsProtectionActiveProperty, value);
    }

    public OledCareIconSurface Surface
    {
        get => (OledCareIconSurface)GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    public void ApplyThemePalette(AppThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        OledCareIconSurface surface = !palette.IsDark
            ? OledCareIconSurface.LightMode
            : palette.IsTrueBlack
                ? OledCareIconSurface.OledBlack
                : OledCareIconSurface.DarkTaskbar;

        Surface = surface;
        var accentBrush = new SolidColorBrush(palette.Accent);
        accentBrush.Freeze();
        Resources["OledCareActiveCrescentBrush"] = accentBrush;
    }

    private static void OnSurfaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is OledCareIconView view && e.NewValue is OledCareIconSurface surface)
        {
            view.ApplySurfaceBrushes(surface);
        }
    }

    private void ApplySurfaceBrushes(OledCareIconSurface surface)
    {
        var (ringBrush, idleBrush) = OledCareIconRenderer.GetBrushes(surface, isActive: false);
        var (_, activeBrush) = OledCareIconRenderer.GetBrushes(surface, isActive: true);
        Resources["OledCareRingBrush"] = ringBrush;
        Resources["OledCareIdleCrescentBrush"] = idleBrush;
        Resources["OledCareActiveCrescentBrush"] = activeBrush;
    }
}
