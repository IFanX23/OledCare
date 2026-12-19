using OledCare.App.Windows;
using OledCare.Core.Models;

namespace OledCare.App.Services;

public sealed class OverlayManager : IDisposable
{
    private readonly Dictionary<string, OverlayWindow> _idleOverlays =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, FocusDimWindow> _focusOverlays =
        new(StringComparer.OrdinalIgnoreCase);

    private bool _disposed;

    public void UpdateIdleOverlay(
        DisplayInfo display,
        IdleStage stage,
        double targetOpacity,
        ScreensaverMode screensaverMode,
        bool excludeFromCapture)
    {
        if (_disposed)
        {
            return;
        }

        if (stage == IdleStage.Active || targetOpacity <= 0.005)
        {
            if (_idleOverlays.TryGetValue(display.HardwareId, out var existing))
            {
                existing.HideOverlay();
            }

            return;
        }

        if (!_idleOverlays.TryGetValue(display.HardwareId, out var overlay))
        {
            overlay = new OverlayWindow();
            _idleOverlays[display.HardwareId] = overlay;
        }

        overlay.ShowOverlay(display.Bounds, targetOpacity, stage, screensaverMode, excludeFromCapture);
    }

    public void UpdateFocusDimOverlay(
        DisplayInfo display,
        bool show,
        ForegroundWindowInfo fgInfo,
        double targetOpacity,
        bool excludeFromCapture)
    {
        if (_disposed)
        {
            return;
        }

        if (!show || targetOpacity <= 0.005)
        {
            if (_focusOverlays.TryGetValue(display.HardwareId, out var existing))
            {
                existing.HideOverlay();
            }

            return;
        }

        if (!_focusOverlays.TryGetValue(display.HardwareId, out var overlay))
        {
            overlay = new FocusDimWindow();
            _focusOverlays[display.HardwareId] = overlay;
        }

        bool activeOnThisDisplay = fgInfo.Hwnd != 0 && fgInfo.MonitorHandle == display.MonitorHandle;
        overlay.ShowBehind(
            fgInfo.Hwnd,
            fgInfo.IsTopmost,
            activeOnThisDisplay,
            display.Bounds,
            targetOpacity,
            excludeFromCapture);
    }

    public void PruneDisconnected(IReadOnlyCollection<string> activeHardwareIds)
    {
        var active = new HashSet<string>(activeHardwareIds, StringComparer.OrdinalIgnoreCase);

        foreach (string key in _idleOverlays.Keys.Where(k => !active.Contains(k)).ToList())
        {
            _idleOverlays[key].CloseOverlay();
            _idleOverlays.Remove(key);
        }

        foreach (string key in _focusOverlays.Keys.Where(k => !active.Contains(k)).ToList())
        {
            _focusOverlays[key].CloseOverlay();
            _focusOverlays.Remove(key);
        }
    }

    public void ClearAllOverlays()
    {
        foreach (var overlay in _idleOverlays.Values)
        {
            overlay.HideOverlay();
        }

        foreach (var focus in _focusOverlays.Values)
        {
            focus.HideOverlay();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var overlay in _idleOverlays.Values)
        {
            overlay.CloseOverlay();
        }
        _idleOverlays.Clear();

        foreach (var focus in _focusOverlays.Values)
        {
            focus.CloseOverlay();
        }
        _focusOverlays.Clear();
    }
}
