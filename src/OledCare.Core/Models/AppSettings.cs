namespace OledCare.Core.Models;

public enum ScreensaverMode
{
    PureBlack = 0,
    DriftingClock = 1,
    BreathingDots = 2
}

public enum SweepPattern
{
    ScrollingColorBars = 0,
    LowAplWipeBar = 1,
    PixelInversionNoise = 2
}

public enum AppColorTheme
{
    OledEmerald = 0,
    OledSapphire = 1,
    OledAmethyst = 2,
    OledAmber = 3,
    OledCrimson = 4,
    OledMono = 5,
    MidnightSlate = 6,
    WarmCharcoal = 7,
    SoftDaylight = 8
}

public sealed class PowerProfileSettings
{
    public int DimDelaySeconds { get; set; } = 180;
    public int BlackoutDelaySeconds { get; set; } = 420;
    public double DimOpacity { get; set; } = 0.55;
    public bool HardwareBacklightDimEnabled { get; set; } = true;
    public int HardwareBacklightDimPercent { get; set; } = 15;

    public static PowerProfileSettings CreateDefaultAc() => new()
    {
        DimDelaySeconds = 180,
        BlackoutDelaySeconds = 420,
        DimOpacity = 0.55,
        HardwareBacklightDimEnabled = true,
        HardwareBacklightDimPercent = 15
    };

    public static PowerProfileSettings CreateDefaultBattery() => new()
    {
        DimDelaySeconds = 90,
        BlackoutDelaySeconds = 210,
        DimOpacity = 0.60,
        HardwareBacklightDimEnabled = true,
        HardwareBacklightDimPercent = 10
    };
}

public sealed class DisplayProtectionPreference
{
    public bool? IsOledProtected { get; set; }
    public int NominalBrightnessPercent { get; set; } = 70;
}

public sealed class AppSettings
{
    public bool ProtectionEnabled { get; set; } = true;
    public bool IndependentPerDisplayIdle { get; set; } = true;
    public ScreensaverMode ScreensaverMode { get; set; } = ScreensaverMode.PureBlack;
    public int MouseJitterDeadzonePx { get; set; } = 6;

    public PowerProfileSettings AcProfile { get; set; } = PowerProfileSettings.CreateDefaultAc();
    public PowerProfileSettings BatteryProfile { get; set; } = PowerProfileSettings.CreateDefaultBattery();

    public bool FocusDimEnabled { get; set; }
    public double FocusDimOpacity { get; set; } = 0.55;

    // Strictly opt-in experimental window nudger (default OFF).
    public bool PixelShiftEnabled { get; set; }
    public int PixelShiftRadiusPx { get; set; } = 2;
    public int PixelShiftIntervalSeconds { get; set; } = 180;
    public int PixelShiftIdleThresholdSeconds { get; set; } = 10;

    public bool PauseOnFullscreen { get; set; } = true;
    public bool PauseOnMediaOrCall { get; set; } = true;
    public List<string> ProcessWhitelist { get; set; } = [];
    public bool GameModeEnabled { get; set; }

    public bool RestReminderEnabled { get; set; } = true;
    public double RestReminderHours { get; set; } = 4.0;
    public int RestAutoResetMinutes { get; set; } = 10;

    public bool ExcludeOverlaysFromCapture { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool StartMinimizedWithWindows { get; set; } = true;
    public int StartupDelaySeconds { get; set; }
    public bool ShowStartupNotification { get; set; } = true;
    public bool StartupPromptDismissed { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public AppColorTheme ColorTheme { get; set; } = AppColorTheme.OledEmerald;

    public Dictionary<string, DisplayProtectionPreference> DisplayPreferences { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public bool IsDisplayOled(DisplayInfo display)
    {
        if (DisplayPreferences.TryGetValue(display.HardwareId, out var pref) &&
            pref.IsOledProtected.HasValue)
        {
            return pref.IsOledProtected.Value;
        }

        return display.LikelyOled;
    }

    public int GetNominalBrightness(DisplayInfo display)
    {
        if (display.CurrentHardwareBrightness.HasValue)
        {
            return Math.Clamp(display.CurrentHardwareBrightness.Value, 1, 100);
        }

        if (DisplayPreferences.TryGetValue(display.HardwareId, out var pref))
        {
            return Math.Clamp(pref.NominalBrightnessPercent, 10, 100);
        }

        return 70;
    }

    public DisplayProtectionPreference GetOrCreatePreference(string hardwareId)
    {
        if (!DisplayPreferences.TryGetValue(hardwareId, out var pref))
        {
            pref = new DisplayProtectionPreference();
            DisplayPreferences[hardwareId] = pref;
        }

        return pref;
    }

    public static AppSettings CreateDefault() => new();
}
