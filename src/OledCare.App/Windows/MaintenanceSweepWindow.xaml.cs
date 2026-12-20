using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OledCare.App.Interop;
using OledCare.Core.Models;

namespace OledCare.App.Windows;

public partial class MaintenanceSweepWindow : Window
{
    private readonly DisplayInfo _targetDisplay;
    private readonly SweepPattern _pattern;
    private readonly TimeSpan _duration;
    private readonly DispatcherTimer _renderTimer;
    private readonly DispatcherTimer _hudHideTimer;
    private readonly DateTime _startUtc;
    private readonly WriteableBitmap _bitmap;
    private readonly byte[] _pixels;
    private readonly int _bmpWidth;
    private readonly int _bmpHeight;
    private readonly Random _rng = new();
    private int _frame;
    private nint _hwnd;

    public MaintenanceSweepWindow(DisplayInfo targetDisplay, SweepPattern pattern, TimeSpan duration)
    {
        InitializeComponent();
        _targetDisplay = targetDisplay;
        _pattern = pattern;
        _duration = duration;
        _startUtc = DateTime.UtcNow;

        (_bmpWidth, _bmpHeight) = pattern == SweepPattern.PixelInversionNoise ? (256, 144) : (320, 180);
        _bitmap = new WriteableBitmap(_bmpWidth, _bmpHeight, 96, 96, PixelFormats.Bgr32, null);
        _pixels = new byte[_bmpWidth * _bmpHeight * 4];
        PatternImage.Source = _bitmap;
        RenderOptions.SetBitmapScalingMode(
            PatternImage,
            pattern == SweepPattern.PixelInversionNoise
                ? BitmapScalingMode.NearestNeighbor
                : BitmapScalingMode.Linear);

        HudTitleText.Text = pattern switch
        {
            SweepPattern.ScrollingColorBars => "Soft Scrolling Color Bars",
            SweepPattern.LowAplWipeBar => "Low-APL Moving Wipe Bar",
            SweepPattern.PixelInversionNoise => "Pixel-Inversion Soft Noise",
            _ => "Retention Sweep"
        };

        _renderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _renderTimer.Tick += OnRenderTick;

        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _hudHideTimer.Tick += (_, _) =>
        {
            HudOverlay.Visibility = Visibility.Collapsed;
            Cursor = Cursors.None;
            _hudHideTimer.Stop();
        };

        Loaded += OnLoaded;
        Closed += OnClosed;
        KeyDown += OnKeyDown;
        MouseMove += (_, _) => ShowHudBriefly();
        MouseDown += (_, _) => ShowHudBriefly();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        RectInt b = _targetDisplay.Bounds;
        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            b.Left,
            b.Top,
            b.Width,
            b.Height,
            NativeMethods.SWP_SHOWWINDOW);

        Focus();
        NativeMethods.SetThreadExecutionState(
            NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED);
        RenderFrame();
        _renderTimer.Start();
        _hudHideTimer.Start();
    }

    private void OnRenderTick(object? sender, EventArgs e)
    {
        TimeSpan remaining = _duration - (DateTime.UtcNow - _startUtc);
        if (remaining <= TimeSpan.Zero)
        {
            Close();
            return;
        }

        HudTimerText.Text = $"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}";
        RenderFrame();
    }

    private void RenderFrame()
    {
        _frame++;
        switch (_pattern)
        {
            case SweepPattern.ScrollingColorBars:
                DrawSoftColorBars();
                break;
            case SweepPattern.LowAplWipeBar:
                DrawLowAplWipeBar();
                break;
            case SweepPattern.PixelInversionNoise:
                DrawSoftNoise();
                break;
        }

        _bitmap.WritePixels(
            new Int32Rect(0, 0, _bmpWidth, _bmpHeight),
            _pixels,
            _bmpWidth * 4,
            0);
    }

    private void DrawSoftColorBars()
    {
        // Intentionally moderate luminance (~45% max) to avoid unnecessary OLED wear.
        (byte R, byte G, byte B)[] palette =
        [
            (115, 32, 32),
            (32, 115, 58),
            (32, 68, 120),
            (96, 96, 96),
            (110, 88, 28),
            (28, 100, 105),
            (88, 38, 108)
        ];

        int shift = _frame * 2;
        int barWidth = Math.Max(16, _bmpWidth / palette.Length);
        int idx = 0;

        for (int y = 0; y < _bmpHeight; y++)
        {
            for (int x = 0; x < _bmpWidth; x++)
            {
                int pos = (x + shift) / barWidth;
                var c = palette[((pos % palette.Length) + palette.Length) % palette.Length];
                _pixels[idx++] = c.B;
                _pixels[idx++] = c.G;
                _pixels[idx++] = c.R;
                _pixels[idx++] = 255;
            }
        }
    }

    private void DrawLowAplWipeBar()
    {
        Array.Clear(_pixels);
        int barWidth = Math.Max(20, _bmpWidth / 12);
        int center = (_frame * 3) % (_bmpWidth + barWidth * 2) - barWidth;

        for (int x = 0; x < _bmpWidth; x++)
        {
            int dist = Math.Abs(x - center);
            if (dist >= barWidth)
            {
                continue;
            }

            double fade = 1.0 - (dist / (double)barWidth);
            byte v = (byte)Math.Round(130 * fade * fade);
            for (int y = 0; y < _bmpHeight; y++)
            {
                int offset = (y * _bmpWidth + x) * 4;
                _pixels[offset] = v;
                _pixels[offset + 1] = v;
                _pixels[offset + 2] = v;
                _pixels[offset + 3] = 255;
            }
        }
    }

    private void DrawSoftNoise()
    {
        // Soft luminance dither in low-to-mid range with subtle polarity swap each frame.
        bool invert = (_frame & 1) == 0;
        for (int i = 0; i < _pixels.Length; i += 4)
        {
            int baseVal = _rng.Next(20, 110);
            byte v = (byte)(invert ? baseVal : 125 - baseVal);
            _pixels[i] = v;
            _pixels[i + 1] = v;
            _pixels[i + 2] = v;
            _pixels[i + 3] = 255;
        }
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
        if (e.Key == Key.Escape)
        {
            Close();
        }
        else if (e.Key == Key.H)
        {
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
        }
        else
        {
            ShowHudBriefly();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
        _renderTimer.Stop();
        _hudHideTimer.Stop();
    }
}
