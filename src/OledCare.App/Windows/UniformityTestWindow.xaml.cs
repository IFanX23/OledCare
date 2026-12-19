using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OledCare.App.Interop;
using OledCare.Core.Models;

namespace OledCare.App.Windows;

public partial class UniformityTestWindow : Window
{
    private sealed record TestSlide(string Name, string Hex, Color Color);

    private static readonly TestSlide[] Slides =
    [
        new("0% Black (True Off Check)", "#000000", Color.FromRgb(0, 0, 0)),
        new("5% Near-Black Grey (Banding/Mura)", "#0D0D0D", Color.FromRgb(13, 13, 13)),
        new("10% Dark Grey (Uniformity)", "#1A1A1A", Color.FromRgb(26, 26, 26)),
        new("20% Grey (Retention Check)", "#333333", Color.FromRgb(51, 51, 51)),
        new("50% Neutral Grey", "#808080", Color.FromRgb(128, 128, 128)),
        new("100% White (Tint/Burn-In Check)", "#FFFFFF", Color.FromRgb(255, 255, 255)),
        new("Red Subpixel Check", "#FF0000", Color.FromRgb(255, 0, 0)),
        new("Green Subpixel Check", "#00FF00", Color.FromRgb(0, 255, 0)),
        new("Blue Subpixel Check", "#0000FF", Color.FromRgb(0, 0, 255)),
        new("Cyan (Green + Blue)", "#00FFFF", Color.FromRgb(0, 255, 255)),
        new("Magenta (Red + Blue)", "#FF00FF", Color.FromRgb(255, 0, 255)),
        new("Yellow (Red + Green)", "#FFFF00", Color.FromRgb(255, 255, 0))
    ];

    private readonly DisplayInfo _targetDisplay;
    private readonly DispatcherTimer _hudHideTimer;
    private int _index;

    public UniformityTestWindow(DisplayInfo targetDisplay)
    {
        InitializeComponent();
        _targetDisplay = targetDisplay;

        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _hudHideTimer.Tick += (_, _) =>
        {
            HudOverlay.Visibility = Visibility.Collapsed;
            Cursor = Cursors.None;
            _hudHideTimer.Stop();
        };

        Loaded += OnLoaded;
        Closed += (_, _) => _hudHideTimer.Stop();
        KeyDown += OnKeyDown;
        MouseLeftButtonDown += (_, _) => Advance(1);
        MouseRightButtonDown += (_, _) => Advance(-1);
        MouseMove += (_, _) => ShowHudBriefly();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        RectInt b = _targetDisplay.Bounds;
        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            b.Left,
            b.Top,
            b.Width,
            b.Height,
            NativeMethods.SWP_SHOWWINDOW);

        ApplySlide();
        Focus();
    }

    private void Advance(int delta)
    {
        _index = ((_index + delta) % Slides.Length + Slides.Length) % Slides.Length;
        ApplySlide();
    }

    private void ApplySlide()
    {
        var slide = Slides[_index];
        var brush = new SolidColorBrush(slide.Color);
        SlideGrid.Background = brush;
        Background = brush;
        SwatchBorder.Background = brush;
        SlideIndexText.Text = $"{_index + 1} / {Slides.Length}";
        SlideNameText.Text = slide.Name;
        SlideHexText.Text = slide.Hex;
        ShowHudBriefly();
    }

    private void ShowHudBriefly()
    {
        HudOverlay.Visibility = Visibility.Visible;
        Cursor = Cursors.Arrow;
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right or Key.Space or Key.Down:
                Advance(1);
                break;
            case Key.Left or Key.Up or Key.Back:
                Advance(-1);
                break;
            case Key.H:
                if (HudOverlay.Visibility == Visibility.Visible)
                {
                    HudOverlay.Visibility = Visibility.Collapsed;
                    Cursor = Cursors.None;
                    _hudHideTimer.Stop();
                }
                else
                {
                    ShowHudBriefly();
                }
                break;
            case Key.Escape:
                Close();
                break;
        }
    }
}
