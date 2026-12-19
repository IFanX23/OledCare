namespace OledCare.Core.Logic;

public static class WearCalculator
{
    public const int MinBrightnessPercent = 10;
    public const int MaxBrightnessPercent = 100;
    public const double EmpiricalGamma = 1.5;

    /// <summary>
    /// Empirical brightness-weighted stress factor: pow(clamp(b, 10, 100) / 100, 1.5).
    /// </summary>
    public static double ComputeStressFactor(int brightnessPercent)
    {
        double clamped = Math.Clamp(brightnessPercent, MinBrightnessPercent, MaxBrightnessPercent);
        return Math.Pow(clamped / 100.0, EmpiricalGamma);
    }

    public static double ComputeEffectiveMinutes(double activeMinutes, int brightnessPercent)
    {
        if (activeMinutes <= 0 || double.IsNaN(activeMinutes) || double.IsInfinity(activeMinutes))
        {
            return 0;
        }

        return activeMinutes * ComputeStressFactor(brightnessPercent);
    }

    public static bool IsRestReminderDue(
        double cycleActiveMinutes,
        double thresholdHours,
        DateTime nowUtc,
        DateTime? snoozeUntilUtc)
    {
        if (thresholdHours <= 0)
        {
            return false;
        }

        if (snoozeUntilUtc.HasValue && nowUtc < snoozeUntilUtc.Value)
        {
            return false;
        }

        return cycleActiveMinutes >= thresholdHours * 60.0;
    }

    public static bool ShouldAutoResetCycle(double continuousRestSeconds, int resetMinutes)
    {
        int clampedMinutes = Math.Max(1, resetMinutes);
        return continuousRestSeconds >= clampedMinutes * 60.0;
    }
}
