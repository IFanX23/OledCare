using OledCare.Core.Models;

namespace OledCare.Core.Logic;

public static class IdleStateMachine
{
    public static (IdleStage Stage, double TargetOpacity) Evaluate(
        double idleSeconds,
        PowerProfileSettings profile,
        PauseReason pauseReason)
    {
        if (pauseReason != PauseReason.None)
        {
            return (IdleStage.Active, 0.0);
        }

        double safeIdle = Math.Max(0.0, idleSeconds);

        if (profile.BlackoutDelaySeconds > 0 && safeIdle >= profile.BlackoutDelaySeconds)
        {
            return (IdleStage.Blackout, 1.0);
        }

        bool dimEnabled = profile.DimDelaySeconds > 0 &&
                          (profile.BlackoutDelaySeconds <= 0 || profile.DimDelaySeconds < profile.BlackoutDelaySeconds);

        if (dimEnabled && safeIdle >= profile.DimDelaySeconds)
        {
            return (IdleStage.Dimmed, Math.Clamp(profile.DimOpacity, 0.10, 0.90));
        }

        return (IdleStage.Active, 0.0);
    }
}
