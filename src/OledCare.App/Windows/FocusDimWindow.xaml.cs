using System.Windows;
using System.Windows.Interop;
using OledCare.App.Interop;
using OledCare.Core.Models;

namespace OledCare.App.Windows;

public partial class FocusDimWindow : Window
{
    private nint _hwnd;
    private bool _excludeFromCapture = true;
    private bool _isClosing;
    private RectInt? _lastAppliedBounds;
    private nint? _lastInsertAfter;
    private double _lastAppliedOpacity = -1;

    public FocusDimWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyWindowStyles();
    }

    public void ShowBehind(
        nint activeHwnd,
        bool activeIsTopmost,
        bool activeOnSameDisplay,
        RectInt bounds,
        double targetOpacity,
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
        double clamped = Math.Clamp(targetOpacity, 0.10, 0.90);
        if (Math.Abs(clamped - _lastAppliedOpacity) > 0.001 || wasHidden)
        {
            _lastAppliedOpacity = clamped;
            DimBackdrop.Opacity = clamped;
        }

        // Strictly non-topmost: place immediately behind activeHwnd when it is a standard window on this monitor,
        // otherwise place at HWND_TOP of the non-topmost band (still beneath taskbar & topmost overlays).
        nint insertAfter = activeOnSameDisplay && activeHwnd != 0 && !activeIsTopmost
            ? activeHwnd
            : NativeMethods.HWND_TOP;

        if (wasHidden || _lastAppliedBounds != bounds || _lastInsertAfter != insertAfter)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                insertAfter,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            _lastAppliedBounds = bounds;
            _lastInsertAfter = insertAfter;
        }
    }

    public void HideOverlay()
    {
        DimBackdrop.Opacity = 0;
        _lastAppliedBounds = null;
        _lastInsertAfter = null;
        _lastAppliedOpacity = -1;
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
        exStyle &= ~NativeMethods.WS_EX_TOPMOST;
        NativeMethods.SetWindowLongPtrSafe(_hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);

        NativeMethods.SetWindowDisplayAffinity(
            _hwnd,
            _excludeFromCapture ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE);
    }
}
