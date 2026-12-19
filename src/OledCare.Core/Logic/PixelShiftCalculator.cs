using OledCare.Core.Models;

namespace OledCare.Core.Logic;

public readonly record struct ShiftResult(
    bool ShouldMove,
    RectInt TargetRect,
    int NewAppliedDx,
    int NewAppliedDy);

public static class PixelShiftCalculator
{
    private static readonly (int Dx, int Dy)[] OrbitDirections =
    [
        (1, 0),
        (1, 1),
        (0, 1),
        (-1, 1),
        (-1, 0),
        (-1, -1),
        (0, -1),
        (1, -1)
    ];

    public const int OrbitStepCount = 8;

    public static (int Dx, int Dy) GetOrbitOffset(int stepIndex, int radiusPx)
    {
        int r = Math.Max(0, radiusPx);
        int idx = ((stepIndex % OrbitDirections.Length) + OrbitDirections.Length) % OrbitDirections.Length;
        var (dx, dy) = OrbitDirections[idx];
        return (dx * r, dy * r);
    }

    public static ShiftResult ComputeNextShift(
        RectInt currentRect,
        int currentAppliedDx,
        int currentAppliedDy,
        int stepIndex,
        int radiusPx,
        RectInt workArea)
    {
        if (radiusPx <= 0 || currentRect.IsEmpty || workArea.IsEmpty)
        {
            return new ShiftResult(false, currentRect, currentAppliedDx, currentAppliedDy);
        }

        RectInt baseRect = ComputeRestoreRect(currentRect, currentAppliedDx, currentAppliedDy);
        if (baseRect.Width >= workArea.Width || baseRect.Height >= workArea.Height)
        {
            return new ShiftResult(false, currentRect, currentAppliedDx, currentAppliedDy);
        }

        var (desiredDx, desiredDy) = GetOrbitOffset(stepIndex, radiusPx);

        int targetLeft = Math.Clamp(baseRect.Left + desiredDx, workArea.Left, workArea.Right - baseRect.Width);
        int targetTop = Math.Clamp(baseRect.Top + desiredDy, workArea.Top, workArea.Bottom - baseRect.Height);

        int newAppliedDx = targetLeft - baseRect.Left;
        int newAppliedDy = targetTop - baseRect.Top;

        RectInt targetRect = new(targetLeft, targetTop, targetLeft + baseRect.Width, targetTop + baseRect.Height);
        bool moved = targetRect != currentRect;
        return new ShiftResult(moved, targetRect, newAppliedDx, newAppliedDy);
    }

    public static RectInt ComputeRestoreRect(RectInt currentRect, int appliedDx, int appliedDy) =>
        currentRect.Offset(-appliedDx, -appliedDy);
}
