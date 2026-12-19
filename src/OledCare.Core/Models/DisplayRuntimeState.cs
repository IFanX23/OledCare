namespace OledCare.Core.Models;

public enum IdleStage
{
    Active = 0,
    Dimmed = 1,
    Blackout = 2
}

public enum PauseReason
{
    None = 0,
    GlobalDisabled = 1,
    ManualPause = 2,
    GameMode = 3,
    FullscreenApp = 4,
    MediaOrCall = 5,
    WhitelistedProcess = 6,
    SessionLocked = 7,
    MaintenanceActive = 8
}

public sealed class DisplayRuntimeState
{
    public string HardwareId { get; set; } = string.Empty;
    public IdleStage Stage { get; set; } = IdleStage.Active;
    public PauseReason PauseReason { get; set; } = PauseReason.None;
    public string PauseDetail { get; set; } = string.Empty;
    public double IdleSeconds { get; set; }
    public DateTime LastActivityUtc { get; set; } = DateTime.UtcNow;
    public double CurrentOpacity { get; set; }
    public bool FocusDimActive { get; set; }
    public bool RestReminderDue { get; set; }
    public double ContinuousRestSeconds { get; set; }
    public DateTime? LastNotifiedCycleUtc { get; set; }
    public DateTime? SnoozeUntilUtc { get; set; }
}
