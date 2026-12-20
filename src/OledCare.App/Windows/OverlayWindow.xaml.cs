using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OledCare.App.Interop;
using OledCare.Core.Models;

namespace OledCare.App.Windows;

public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _screensaverTimer;
    private readonly Random _rng = new();
    private nint _hwnd;
    private bool _excludeFromCapture = true;
    private bool _isClosing;
    private double _currentTargetOpacity = -1;
    private int _driftTicks;
    private double _breathPhase;
    private IdleStage _lastStage = IdleStage.Active;
    private ScreensaverMode _lastMode = ScreensaverMode.PureBlack;
    private RectInt? _lastAppliedBounds;
    private bool _pendingInitialReposition;

    public OverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        ScreensaverCanvas.SizeChanged += OnScreensaverCanvasSizeChanged;

        _screensaverTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _screensaverTimer.Tick += OnScreensaverTick;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyWindowStyles();
    }

    public void ShowOverlay(
        RectInt bounds,
        double targetOpacity,
        IdleStage stage,
        ScreensaverMode mode,
        bool excludeFromCapture)
    {
        bool wasHidden = !IsVisible;
        if (wasHidden)
        {
            Show();
        }

        if (_hwnd == 0)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyWindowStyles();
        }
        else if (_excludeFromCapture != excludeFromCapture)
        {
            _excludeFromCapture = excludeFromCapture;
            NativeMethods.SetWindowDisplayAffinity(
                _hwnd,
                excludeFromCapture ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE);
        }

        _excludeFromCapture = excludeFromCapture;

        if (wasHidden || _lastAppliedBounds != bounds)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            _lastAppliedBounds = bounds;
        }

        double clamped = Math.Clamp(targetOpacity, 0.0, 1.0);
        if (Math.Abs(clamped - _currentTargetOpacity) > 0.005 || wasHidden)
        {
            _currentTargetOpacity = clamped;
            var anim = new DoubleAnimation(clamped, TimeSpan.FromMilliseconds(stage == IdleStage.Blackout ? 350 : 280))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            DimBackdrop.BeginAnimation(OpacityProperty, anim);
        }

        UpdateScreensaverVisuals(stage, mode);
    }

    public void HideOverlay()
    {
        _screensaverTimer.Stop();
        ScreensaverCanvas.Visibility = Visibility.Collapsed;
        ClockPanel.Visibility = Visibility.Collapsed;
        DotsPanel.Visibility = Visibility.Collapsed;
        _currentTargetOpacity = -1;
        _lastStage = IdleStage.Active;
        _lastAppliedBounds = null;
        _pendingInitialReposition = false;

        DimBackdrop.BeginAnimation(OpacityProperty, null);
        DimBackdrop.Opacity = 0;

        if (IsVisible)
        {
            Hide();
        }
    }

    public void CloseOverlay()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        _screensaverTimer.Stop();
        try
        {
            Close();
        }
        catch
        {
            // Ignore shutdown races.
        }
    }

    private void ApplyWindowStyles()
    {
        if (_hwnd == 0)
        {
            return;
        }

        long exStyle = NativeMethods.GetWindowLongPtrSafe(_hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_LAYERED |
                   NativeMethods.WS_EX_TRANSPARENT |
                   NativeMethods.WS_EX_TOOLWINDOW |
                   NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtrSafe(_hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);

        NativeMethods.SetWindowDisplayAffinity(
            _hwnd,
            _excludeFromCapture ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE);
    }

    private void UpdateScreensaverVisuals(IdleStage stage, ScreensaverMode mode)
    {
        bool showSaver = stage == IdleStage.Blackout && mode != ScreensaverMode.PureBlack;
        if (!showSaver)
        {
            _screensaverTimer.Stop();
            ScreensaverCanvas.Visibility = Visibility.Collapsed;
            ClockPanel.Visibility = Visibility.Collapsed;
            DotsPanel.Visibility = Visibility.Collapsed;
            _lastStage = stage;
            _lastMode = mode;
            return;
        }

        ScreensaverCanvas.Visibility = Visibility.Visible;
        ClockPanel.Visibility = mode == ScreensaverMode.DriftingClock ? Visibility.Visible : Visibility.Collapsed;
        DotsPanel.Visibility = mode == ScreensaverMode.BreathingDots ? Visibility.Visible : Visibility.Collapsed;

        if (_lastStage != stage || _lastMode != mode || !_screensaverTimer.IsEnabled)
        {
            _lastStage = stage;
            _lastMode = mode;
            _driftTicks = 0;
            UpdateClockAndPosition(forceReposition: true);
            _screensaverTimer.Start();
        }
    }

    private void OnScreensaverTick(object? sender, EventArgs e)
    {
        _driftTicks++;
        if (_lastMode == ScreensaverMode.DriftingClock)
        {
            UpdateClockAndPosition(forceReposition: _driftTicks % 180 == 0); // every 45s
        }
        else if (_lastMode == ScreensaverMode.BreathingDots)
        {
            _breathPhase += 0.16;
            double b1 = 0.05 + 0.15 * (0.5 + 0.5 * Math.Sin(_breathPhase));
            double b2 = 0.05 + 0.15 * (0.5 + 0.5 * Math.Sin(_breathPhase + 1.1));
            double b3 = 0.05 + 0.15 * (0.5 + 0.5 * Math.Sin(_breathPhase + 2.2));
            Dot1.Opacity = b1;
            Dot2.Opacity = b2;
            Dot3.Opacity = b3;

            if (_driftTicks % 120 == 0) // every 30s
            {
                RepositionElement(DotsPanel, 90, 40);
            }
        }
    }

    private void UpdateClockAndPosition(bool forceReposition)
    {
        DateTime now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm");
        DateText.Text = now.ToString("ddd, dd MMM");

        if (forceReposition)
        {
            if (_lastMode == ScreensaverMode.DriftingClock)
            {
                RepositionElement(ClockPanel, 240, 120);
            }
            else if (_lastMode == ScreensaverMode.BreathingDots)
            {
                RepositionElement(DotsPanel, 90, 40);
            }
        }
    }

    private void OnScreensaverCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_pendingInitialReposition ||
            ScreensaverCanvas.Visibility != Visibility.Visible ||
            ScreensaverCanvas.ActualWidth <= 0 ||
            ScreensaverCanvas.ActualHeight <= 0)
        {
            return;
        }

        _pendingInitialReposition = false;
        if (_lastMode == ScreensaverMode.DriftingClock)
        {
            RepositionElement(ClockPanel, 240, 120);
        }
        else if (_lastMode == ScreensaverMode.BreathingDots)
        {
            RepositionElement(DotsPanel, 90, 40);
        }
    }

    private void RepositionElement(FrameworkElement element, double estWidth, double estHeight)
    {
        double w = ScreensaverCanvas.ActualWidth > 0 ? ScreensaverCanvas.ActualWidth : ActualWidth;
        double h = ScreensaverCanvas.ActualHeight > 0 ? ScreensaverCanvas.ActualHeight : ActualHeight;

        if (w <= 0 || h <= 0)
        {
            _pendingInitialReposition = true;
            if (_lastAppliedBounds is { IsEmpty: false } b)
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                w = b.Width / scaleX;
                h = b.Height / scaleY;
            }
            else
            {
                w = 1280;
                h = 720;
            }
        }

        double elemW = element.ActualWidth > 0 ? element.ActualWidth : estWidth;
        double elemH = element.ActualHeight > 0 ? element.ActualHeight : estHeight;
        double marginX = Math.Max(40, w * 0.10);
        double marginY = Math.Max(40, h * 0.10);
        double maxX = Math.Max(marginX, w - elemW - marginX);
        double maxY = Math.Max(marginY, h - elemH - marginY);

        double x = marginX + _rng.NextDouble() * (maxX - marginX);
        double y = marginY + _rng.NextDouble() * (maxY - marginY);
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
    }
}
