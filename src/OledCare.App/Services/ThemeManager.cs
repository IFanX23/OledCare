using System.Windows;
using System.Windows.Media;
using OledCare.Core.Models;

namespace OledCare.App.Services;

public sealed record AppThemePalette(
    AppColorTheme Id,
    string DisplayName,
    string Tagline,
    bool IsDark,
    bool IsTrueBlack,
    // Core surfaces, borders, text
    Color Bg,
    Color Sidebar,
    Color Card,
    Color ChipBg,
    Color SurfaceHover,
    Color ButtonHoverBg,
    Color ButtonHoverBorder,
    Color ButtonPressedBg,
    Color Border,
    Color BorderBright,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    // Accent
    Color Accent,
    Color AccentDim,
    Color AccentSoftText,
    Color AccentButtonBg,
    Color AccentButtonHoverBg,
    Color AccentButtonPressedBg,
    Color AccentForeground,
    Color AccentSurfaceBg,
    Color AccentSurfaceBorder,
    // Control chrome
    Color NavHoverBg,
    Color NavActiveBg,
    Color ToggleOffBg,
    Color ToggleOffBorder,
    Color ToggleOffThumb,
    Color InputBg,
    Color PopupBg,
    Color ComboHoverBg,
    Color ComboSelectedBg,
    Color ListBg,
    Color SliderTrack,
    Color SliderThumbFill,
    Color ScrollThumb,
    // Semantic Warning
    Color Warning,
    Color WarningBg,
    Color WarningBorder,
    Color WarningText,
    Color WarningSubtext,
    Color WarningButtonBg,
    Color WarningButtonBorder,
    Color WarningButtonFg,
    Color WarningButtonHoverBg,
    // Semantic Danger
    Color Danger,
    Color DangerBg,
    Color DangerButtonBg,
    Color DangerButtonBorder,
    Color DangerButtonFg,
    Color DangerButtonHoverBg,
    // Display status pills
    Color PillNeutralBg,
    Color PillNeutralFg,
    Color PillInfoBg,
    Color PillInfoFg,
    Color PillHighlightBg,
    Color PillHighlightFg);

public static class ThemeManager
{
    public const string PaletteMarkerKey = "__OledCarePalette";
    private const string DefaultPaletteFileName = "OledPaletteDefault.xaml";

    internal static readonly IReadOnlyList<string> RequiredColorKeys =
    [
        "OledBgColor",
        "OledSidebarColor",
        "OledCardColor",
        "OledChipBgColor",
        "OledSurfaceHoverColor",
        "OledButtonHoverBgColor",
        "OledButtonHoverBorderColor",
        "OledButtonPressedBgColor",
        "OledBorderColor",
        "OledBorderBrightColor",
        "OledTextPrimaryColor",
        "OledTextSecondaryColor",
        "OledTextMutedColor",
        "OledAccentColor",
        "OledAccentDimColor",
        "OledAccentSoftTextColor",
        "OledAccentButtonBgColor",
        "OledAccentButtonHoverBgColor",
        "OledAccentButtonPressedBgColor",
        "OledAccentForegroundColor",
        "OledAccentSurfaceBgColor",
        "OledAccentSurfaceBorderColor",
        "OledNavHoverBgColor",
        "OledNavActiveBgColor",
        "OledToggleOffBgColor",
        "OledToggleOffBorderColor",
        "OledToggleOffThumbColor",
        "OledInputBgColor",
        "OledPopupBgColor",
        "OledComboHoverBgColor",
        "OledComboSelectedBgColor",
        "OledListBgColor",
        "OledSliderTrackColor",
        "OledSliderThumbFillColor",
        "OledScrollThumbColor",
        "OledWarningColor",
        "OledWarningBgColor",
        "OledWarningBorderColor",
        "OledWarningTextColor",
        "OledWarningSubtextColor",
        "OledWarningButtonBgColor",
        "OledWarningButtonBorderColor",
        "OledWarningButtonFgColor",
        "OledWarningButtonHoverBgColor",
        "OledDangerColor",
        "OledDangerBgColor",
        "OledDangerButtonBgColor",
        "OledDangerButtonBorderColor",
        "OledDangerButtonFgColor",
        "OledDangerButtonHoverBgColor",
        "OledPillNeutralBgColor",
        "OledPillNeutralFgColor",
        "OledPillInfoBgColor",
        "OledPillInfoFgColor",
        "OledPillHighlightBgColor",
        "OledPillHighlightFgColor"
    ];

    internal static readonly IReadOnlyList<string> RequiredBrushKeys =
    [
        "OledBgBrush",
        "OledSidebarBrush",
        "OledCardBrush",
        "OledChipBgBrush",
        "OledSurfaceHoverBrush",
        "OledButtonHoverBgBrush",
        "OledButtonHoverBorderBrush",
        "OledButtonPressedBgBrush",
        "OledBorderBrush",
        "OledBorderBrightBrush",
        "OledTextPrimaryBrush",
        "OledTextSecondaryBrush",
        "OledTextMutedBrush",
        "OledAccentBrush",
        "OledAccentDimBrush",
        "OledAccentSoftTextBrush",
        "OledAccentButtonBgBrush",
        "OledAccentButtonHoverBgBrush",
        "OledAccentButtonPressedBgBrush",
        "OledAccentForegroundBrush",
        "OledAccentSurfaceBgBrush",
        "OledAccentSurfaceBorderBrush",
        "OledNavHoverBgBrush",
        "OledNavActiveBgBrush",
        "OledToggleOffBgBrush",
        "OledToggleOffBorderBrush",
        "OledToggleOffThumbBrush",
        "OledInputBgBrush",
        "OledPopupBgBrush",
        "OledComboHoverBgBrush",
        "OledComboSelectedBgBrush",
        "OledListBgBrush",
        "OledSliderTrackBrush",
        "OledSliderThumbFillBrush",
        "OledScrollThumbBrush",
        "OledWarningBrush",
        "OledWarningBgBrush",
        "OledWarningBorderBrush",
        "OledWarningTextBrush",
        "OledWarningSubtextBrush",
        "OledWarningButtonBgBrush",
        "OledWarningButtonBorderBrush",
        "OledWarningButtonFgBrush",
        "OledWarningButtonHoverBgBrush",
        "OledDangerBrush",
        "OledDangerBgBrush",
        "OledDangerButtonBgBrush",
        "OledDangerButtonBorderBrush",
        "OledDangerButtonFgBrush",
        "OledDangerButtonHoverBgBrush",
        "OledPillNeutralBgBrush",
        "OledPillNeutralFgBrush",
        "OledPillInfoBgBrush",
        "OledPillInfoFgBrush",
        "OledPillHighlightBgBrush",
        "OledPillHighlightFgBrush"
    ];

    public static IReadOnlyList<AppThemePalette> AllThemes { get; } =
    [
        // 1. OLED Emerald (preserves original OledCare default palette pixel-for-pixel)
        new(
            Id: AppColorTheme.OledEmerald,
            DisplayName: "OLED Emerald",
            Tagline: "True-Black · Default",
            IsDark: true,
            IsTrueBlack: true,
            Bg: Hex(0x000000),
            Sidebar: Hex(0x060608),
            Card: Hex(0x0B0B0E),
            ChipBg: Hex(0x0E0E13),
            SurfaceHover: Hex(0x141419),
            ButtonHoverBg: Hex(0x1F1F27),
            ButtonHoverBorder: Hex(0x3D3D4A),
            ButtonPressedBg: Hex(0x0F0F13),
            Border: Hex(0x1D1D25),
            BorderBright: Hex(0x2B2B36),
            TextPrimary: Hex(0xE4E4E7),
            TextSecondary: Hex(0x8E8E98),
            TextMuted: Hex(0x5B5B66),
            Accent: Hex(0x10B981),
            AccentDim: Hex(0x0B2A20),
            AccentSoftText: Hex(0x6EE7B7),
            AccentButtonBg: Hex(0x0E9F6E),
            AccentButtonHoverBg: Hex(0x10B981),
            AccentButtonPressedBg: Hex(0x059669),
            AccentForeground: Hex(0x03120D),
            AccentSurfaceBg: Hex(0x0A120F),
            AccentSurfaceBorder: Hex(0x19382C),
            NavHoverBg: Hex(0x111116),
            NavActiveBg: Hex(0x0C1914),
            ToggleOffBg: Hex(0x1B1B22),
            ToggleOffBorder: Hex(0x2D2D38),
            ToggleOffThumb: Hex(0x8E8E98),
            InputBg: Hex(0x09090C),
            PopupBg: Hex(0x0E0E13),
            ComboHoverBg: Hex(0x1A2621),
            ComboSelectedBg: Hex(0x0E2E22),
            ListBg: Hex(0x070709),
            SliderTrack: Hex(0x1E1E26),
            SliderThumbFill: Hex(0xE4E4E7),
            ScrollThumb: Hex(0x2A2A34),
            Warning: Hex(0xF59E0B),
            WarningBg: Hex(0x1F1606),
            WarningBorder: Hex(0x92400E),
            WarningText: Hex(0xFCD34D),
            WarningSubtext: Hex(0xFDE68A),
            WarningButtonBg: Hex(0x2A1E06),
            WarningButtonBorder: Hex(0xB45309),
            WarningButtonFg: Hex(0xFCD34D),
            WarningButtonHoverBg: Hex(0x3A2908),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x220B0B),
            DangerButtonBg: Hex(0x2A0B0B),
            DangerButtonBorder: Hex(0x991B1B),
            DangerButtonFg: Hex(0xFCA5A5),
            DangerButtonHoverBg: Hex(0x3C1010),
            PillNeutralBg: Hex(0x1A1A22),
            PillNeutralFg: Hex(0x8E8E98),
            PillInfoBg: Hex(0x161B26),
            PillInfoFg: Hex(0x93C5FD),
            PillHighlightBg: Hex(0x1F2612),
            PillHighlightFg: Hex(0xBEF264)),

        // 2. OLED Sapphire
        new(
            Id: AppColorTheme.OledSapphire,
            DisplayName: "OLED Sapphire",
            Tagline: "True-Black · Cyan Blue",
            IsDark: true,
            IsTrueBlack: true,
            Bg: Hex(0x000000),
            Sidebar: Hex(0x04070C),
            Card: Hex(0x090D14),
            ChipBg: Hex(0x0C121C),
            SurfaceHover: Hex(0x111826),
            ButtonHoverBg: Hex(0x192335),
            ButtonHoverBorder: Hex(0x31415A),
            ButtonPressedBg: Hex(0x0C121C),
            Border: Hex(0x1A2332),
            BorderBright: Hex(0x27354A),
            TextPrimary: Hex(0xE6EEF8),
            TextSecondary: Hex(0x8B9BB2),
            TextMuted: Hex(0x55647B),
            Accent: Hex(0x38BDF8),
            AccentDim: Hex(0x0A2436),
            AccentSoftText: Hex(0x7DD3FC),
            AccentButtonBg: Hex(0x0EA5E9),
            AccentButtonHoverBg: Hex(0x38BDF8),
            AccentButtonPressedBg: Hex(0x0284C7),
            AccentForeground: Hex(0x03131F),
            AccentSurfaceBg: Hex(0x08131E),
            AccentSurfaceBorder: Hex(0x15354D),
            NavHoverBg: Hex(0x0E1520),
            NavActiveBg: Hex(0x0A1A29),
            ToggleOffBg: Hex(0x161E2B),
            ToggleOffBorder: Hex(0x263449),
            ToggleOffThumb: Hex(0x8B9BB2),
            InputBg: Hex(0x070B11),
            PopupBg: Hex(0x0C121B),
            ComboHoverBg: Hex(0x132234),
            ComboSelectedBg: Hex(0x0D2B42),
            ListBg: Hex(0x06090F),
            SliderTrack: Hex(0x1A2332),
            SliderThumbFill: Hex(0xE6EEF8),
            ScrollThumb: Hex(0x273448),
            Warning: Hex(0xF59E0B),
            WarningBg: Hex(0x1E1506),
            WarningBorder: Hex(0x92400E),
            WarningText: Hex(0xFCD34D),
            WarningSubtext: Hex(0xFDE68A),
            WarningButtonBg: Hex(0x291C06),
            WarningButtonBorder: Hex(0xB45309),
            WarningButtonFg: Hex(0xFCD34D),
            WarningButtonHoverBg: Hex(0x3A2808),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x220B0E),
            DangerButtonBg: Hex(0x2A0B0F),
            DangerButtonBorder: Hex(0x991B1B),
            DangerButtonFg: Hex(0xFCA5A5),
            DangerButtonHoverBg: Hex(0x3C1016),
            PillNeutralBg: Hex(0x161E2B),
            PillNeutralFg: Hex(0x8B9BB2),
            PillInfoBg: Hex(0x171B2E),
            PillInfoFg: Hex(0xA5B4FC),
            PillHighlightBg: Hex(0x102522),
            PillHighlightFg: Hex(0x5EEAD4)),

        // 3. OLED Amethyst
        new(
            Id: AppColorTheme.OledAmethyst,
            DisplayName: "OLED Amethyst",
            Tagline: "True-Black · Violet",
            IsDark: true,
            IsTrueBlack: true,
            Bg: Hex(0x000000),
            Sidebar: Hex(0x07050C),
            Card: Hex(0x0D0914),
            ChipBg: Hex(0x120D1B),
            SurfaceHover: Hex(0x171124),
            ButtonHoverBg: Hex(0x221934),
            ButtonHoverBorder: Hex(0x3E2F59),
            ButtonPressedBg: Hex(0x110C1A),
            Border: Hex(0x221A30),
            BorderBright: Hex(0x322645),
            TextPrimary: Hex(0xEEEAF6),
            TextSecondary: Hex(0x9A90AC),
            TextMuted: Hex(0x635975),
            Accent: Hex(0xA855F7),
            AccentDim: Hex(0x241138),
            AccentSoftText: Hex(0xD8B4FE),
            AccentButtonBg: Hex(0x7E22CE),
            AccentButtonHoverBg: Hex(0x9333EA),
            AccentButtonPressedBg: Hex(0x6B21A8),
            AccentForeground: Hex(0xFAF5FF),
            AccentSurfaceBg: Hex(0x140B1F),
            AccentSurfaceBorder: Hex(0x381D52),
            NavHoverBg: Hex(0x130E1D),
            NavActiveBg: Hex(0x1B1029),
            ToggleOffBg: Hex(0x1F182B),
            ToggleOffBorder: Hex(0x332747),
            ToggleOffThumb: Hex(0x9A90AC),
            InputBg: Hex(0x0A0710),
            PopupBg: Hex(0x110C1A),
            ComboHoverBg: Hex(0x211533),
            ComboSelectedBg: Hex(0x2A1642),
            ListBg: Hex(0x08060D),
            SliderTrack: Hex(0x231B32),
            SliderThumbFill: Hex(0xEEEAF6),
            ScrollThumb: Hex(0x332847),
            Warning: Hex(0xF59E0B),
            WarningBg: Hex(0x1F1506),
            WarningBorder: Hex(0x92400E),
            WarningText: Hex(0xFCD34D),
            WarningSubtext: Hex(0xFDE68A),
            WarningButtonBg: Hex(0x2A1C06),
            WarningButtonBorder: Hex(0xB45309),
            WarningButtonFg: Hex(0xFCD34D),
            WarningButtonHoverBg: Hex(0x3B2809),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x240A10),
            DangerButtonBg: Hex(0x2C0B12),
            DangerButtonBorder: Hex(0x9F1239),
            DangerButtonFg: Hex(0xFDA4AF),
            DangerButtonHoverBg: Hex(0x3E101A),
            PillNeutralBg: Hex(0x1D1728),
            PillNeutralFg: Hex(0x9A90AC),
            PillInfoBg: Hex(0x151B2B),
            PillInfoFg: Hex(0x93C5FD),
            PillHighlightBg: Hex(0x1D2514),
            PillHighlightFg: Hex(0xBEF264)),

        // 4. OLED Amber (Low-Blue warm dark theme; copper-orange Warning stays distinct from gold Accent)
        new(
            Id: AppColorTheme.OledAmber,
            DisplayName: "OLED Amber",
            Tagline: "True-Black · Low-Blue",
            IsDark: true,
            IsTrueBlack: true,
            Bg: Hex(0x000000),
            Sidebar: Hex(0x080604),
            Card: Hex(0x100C07),
            ChipBg: Hex(0x16110A),
            SurfaceHover: Hex(0x1B150D),
            ButtonHoverBg: Hex(0x271E12),
            ButtonHoverBorder: Hex(0x463621),
            ButtonPressedBg: Hex(0x140F09),
            Border: Hex(0x261E14),
            BorderBright: Hex(0x382C1D),
            TextPrimary: Hex(0xF3EFE6),
            TextSecondary: Hex(0xA69986),
            TextMuted: Hex(0x6E6252),
            Accent: Hex(0xFBBF24),
            AccentDim: Hex(0x2E2106),
            AccentSoftText: Hex(0xFDE68A),
            AccentButtonBg: Hex(0xD97706),
            AccentButtonHoverBg: Hex(0xF59E0B),
            AccentButtonPressedBg: Hex(0xB45309),
            AccentForeground: Hex(0x140B02),
            AccentSurfaceBg: Hex(0x191206),
            AccentSurfaceBorder: Hex(0x44300E),
            NavHoverBg: Hex(0x17120B),
            NavActiveBg: Hex(0x221909),
            ToggleOffBg: Hex(0x221B12),
            ToggleOffBorder: Hex(0x372C1E),
            ToggleOffThumb: Hex(0xA69986),
            InputBg: Hex(0x0B0805),
            PopupBg: Hex(0x140F09),
            ComboHoverBg: Hex(0x241B0D),
            ComboSelectedBg: Hex(0x33240B),
            ListBg: Hex(0x090704),
            SliderTrack: Hex(0x271F14),
            SliderThumbFill: Hex(0xF3EFE6),
            ScrollThumb: Hex(0x382D1F),
            Warning: Hex(0xF97316),
            WarningBg: Hex(0x231105),
            WarningBorder: Hex(0x9A3412),
            WarningText: Hex(0xFDBA74),
            WarningSubtext: Hex(0xFED7AA),
            WarningButtonBg: Hex(0x2E1607),
            WarningButtonBorder: Hex(0xC2410C),
            WarningButtonFg: Hex(0xFDBA74),
            WarningButtonHoverBg: Hex(0x401E09),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x240B09),
            DangerButtonBg: Hex(0x2C0C0A),
            DangerButtonBorder: Hex(0x991B1B),
            DangerButtonFg: Hex(0xFCA5A5),
            DangerButtonHoverBg: Hex(0x3E110E),
            PillNeutralBg: Hex(0x211A11),
            PillNeutralFg: Hex(0xA69986),
            PillInfoBg: Hex(0x181C24),
            PillInfoFg: Hex(0x93C5FD),
            PillHighlightBg: Hex(0x1D2512),
            PillHighlightFg: Hex(0xBEF264)),

        // 5. OLED Crimson (Night Vision)
        new(
            Id: AppColorTheme.OledCrimson,
            DisplayName: "OLED Crimson",
            Tagline: "True-Black · Night Vision",
            IsDark: true,
            IsTrueBlack: true,
            Bg: Hex(0x000000),
            Sidebar: Hex(0x090406),
            Card: Hex(0x11080B),
            ChipBg: Hex(0x170B0F),
            SurfaceHover: Hex(0x1C0E13),
            ButtonHoverBg: Hex(0x28141B),
            ButtonHoverBorder: Hex(0x492632),
            ButtonPressedBg: Hex(0x140A0D),
            Border: Hex(0x28151B),
            BorderBright: Hex(0x3B1F28),
            TextPrimary: Hex(0xF4EAED),
            TextSecondary: Hex(0xA98E97),
            TextMuted: Hex(0x705861),
            Accent: Hex(0xF43F5E),
            AccentDim: Hex(0x310D16),
            AccentSoftText: Hex(0xFDA4AF),
            AccentButtonBg: Hex(0xBE123C),
            AccentButtonHoverBg: Hex(0xE11D48),
            AccentButtonPressedBg: Hex(0x9F1239),
            AccentForeground: Hex(0xFFF1F2),
            AccentSurfaceBg: Hex(0x1B090F),
            AccentSurfaceBorder: Hex(0x4A1826),
            NavHoverBg: Hex(0x180C10),
            NavActiveBg: Hex(0x250D15),
            ToggleOffBg: Hex(0x241419),
            ToggleOffBorder: Hex(0x3A2129),
            ToggleOffThumb: Hex(0xA98E97),
            InputBg: Hex(0x0C0608),
            PopupBg: Hex(0x140A0E),
            ComboHoverBg: Hex(0x26121A),
            ComboSelectedBg: Hex(0x361421),
            ListBg: Hex(0x0A0507),
            SliderTrack: Hex(0x2A161D),
            SliderThumbFill: Hex(0xF4EAED),
            ScrollThumb: Hex(0x3B212A),
            Warning: Hex(0xF59E0B),
            WarningBg: Hex(0x1F1406),
            WarningBorder: Hex(0x92400E),
            WarningText: Hex(0xFCD34D),
            WarningSubtext: Hex(0xFDE68A),
            WarningButtonBg: Hex(0x2B1C06),
            WarningButtonBorder: Hex(0xB45309),
            WarningButtonFg: Hex(0xFCD34D),
            WarningButtonHoverBg: Hex(0x3D2709),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x260A0A),
            DangerButtonBg: Hex(0x2F0B0B),
            DangerButtonBorder: Hex(0xB91C1C),
            DangerButtonFg: Hex(0xFECACA),
            DangerButtonHoverBg: Hex(0x431010),
            PillNeutralBg: Hex(0x221318),
            PillNeutralFg: Hex(0xA98E97),
            PillInfoBg: Hex(0x171A26),
            PillInfoFg: Hex(0x93C5FD),
            PillHighlightBg: Hex(0x1E2413),
            PillHighlightFg: Hex(0xBEF264)),

        // 6. OLED Monochrome
        new(
            Id: AppColorTheme.OledMono,
            DisplayName: "OLED Monochrome",
            Tagline: "True-Black · Minimal",
            IsDark: true,
            IsTrueBlack: true,
            Bg: Hex(0x000000),
            Sidebar: Hex(0x060606),
            Card: Hex(0x0D0D0D),
            ChipBg: Hex(0x121212),
            SurfaceHover: Hex(0x171717),
            ButtonHoverBg: Hex(0x222222),
            ButtonHoverBorder: Hex(0x424242),
            ButtonPressedBg: Hex(0x121212),
            Border: Hex(0x212121),
            BorderBright: Hex(0x333333),
            TextPrimary: Hex(0xF4F4F5),
            TextSecondary: Hex(0x9A9AA0),
            TextMuted: Hex(0x63636B),
            Accent: Hex(0xE4E4E7),
            AccentDim: Hex(0x232326),
            AccentSoftText: Hex(0xFAFAFA),
            AccentButtonBg: Hex(0xE4E4E7),
            AccentButtonHoverBg: Hex(0xFFFFFF),
            AccentButtonPressedBg: Hex(0xD4D4D8),
            AccentForeground: Hex(0x09090B),
            AccentSurfaceBg: Hex(0x141416),
            AccentSurfaceBorder: Hex(0x3A3A40),
            NavHoverBg: Hex(0x141414),
            NavActiveBg: Hex(0x1C1C1F),
            ToggleOffBg: Hex(0x1E1E1E),
            ToggleOffBorder: Hex(0x333333),
            ToggleOffThumb: Hex(0x9A9AA0),
            InputBg: Hex(0x0A0A0A),
            PopupBg: Hex(0x111111),
            ComboHoverBg: Hex(0x1E1E1E),
            ComboSelectedBg: Hex(0x2A2A2D),
            ListBg: Hex(0x080808),
            SliderTrack: Hex(0x242424),
            SliderThumbFill: Hex(0xF4F4F5),
            ScrollThumb: Hex(0x333336),
            Warning: Hex(0xF59E0B),
            WarningBg: Hex(0x1E1607),
            WarningBorder: Hex(0x92400E),
            WarningText: Hex(0xFCD34D),
            WarningSubtext: Hex(0xFDE68A),
            WarningButtonBg: Hex(0x2A1E07),
            WarningButtonBorder: Hex(0xB45309),
            WarningButtonFg: Hex(0xFCD34D),
            WarningButtonHoverBg: Hex(0x3B2A09),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x220C0C),
            DangerButtonBg: Hex(0x2A0C0C),
            DangerButtonBorder: Hex(0x991B1B),
            DangerButtonFg: Hex(0xFCA5A5),
            DangerButtonHoverBg: Hex(0x3C1111),
            PillNeutralBg: Hex(0x1C1C1E),
            PillNeutralFg: Hex(0x9A9AA0),
            PillInfoBg: Hex(0x181B24),
            PillInfoFg: Hex(0x93C5FD),
            PillHighlightBg: Hex(0x202614),
            PillHighlightFg: Hex(0xBEF264)),

        // 7. Midnight Slate (Soft Dark anti-smear)
        new(
            Id: AppColorTheme.MidnightSlate,
            DisplayName: "Midnight Slate",
            Tagline: "Soft Dark · Frost Teal",
            IsDark: true,
            IsTrueBlack: false,
            Bg: Hex(0x0D1117),
            Sidebar: Hex(0x111720),
            Card: Hex(0x161D28),
            ChipBg: Hex(0x1B2432),
            SurfaceHover: Hex(0x1E2837),
            ButtonHoverBg: Hex(0x263345),
            ButtonHoverBorder: Hex(0x3E506A),
            ButtonPressedBg: Hex(0x192230),
            Border: Hex(0x242F40),
            BorderBright: Hex(0x324156),
            TextPrimary: Hex(0xE6EDF3),
            TextSecondary: Hex(0x93A1B3),
            TextMuted: Hex(0x637286),
            Accent: Hex(0x2DD4BF),
            AccentDim: Hex(0x113134),
            AccentSoftText: Hex(0x99F6E4),
            AccentButtonBg: Hex(0x14B8A6),
            AccentButtonHoverBg: Hex(0x2DD4BF),
            AccentButtonPressedBg: Hex(0x0D9488),
            AccentForeground: Hex(0x041A18),
            AccentSurfaceBg: Hex(0x132429),
            AccentSurfaceBorder: Hex(0x1E4B4B),
            NavHoverBg: Hex(0x1A2331),
            NavActiveBg: Hex(0x152A30),
            ToggleOffBg: Hex(0x232E3E),
            ToggleOffBorder: Hex(0x36465C),
            ToggleOffThumb: Hex(0x93A1B3),
            InputBg: Hex(0x111720),
            PopupBg: Hex(0x161D28),
            ComboHoverBg: Hex(0x1F2C3B),
            ComboSelectedBg: Hex(0x17373B),
            ListBg: Hex(0x10161F),
            SliderTrack: Hex(0x273345),
            SliderThumbFill: Hex(0xE6EDF3),
            ScrollThumb: Hex(0x334155),
            Warning: Hex(0xF59E0B),
            WarningBg: Hex(0x261B0A),
            WarningBorder: Hex(0x92400E),
            WarningText: Hex(0xFCD34D),
            WarningSubtext: Hex(0xFDE68A),
            WarningButtonBg: Hex(0x30220C),
            WarningButtonBorder: Hex(0xB45309),
            WarningButtonFg: Hex(0xFCD34D),
            WarningButtonHoverBg: Hex(0x412E0F),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x2B1417),
            DangerButtonBg: Hex(0x331619),
            DangerButtonBorder: Hex(0x991B1B),
            DangerButtonFg: Hex(0xFCA5A5),
            DangerButtonHoverBg: Hex(0x461E22),
            PillNeutralBg: Hex(0x222D3D),
            PillNeutralFg: Hex(0x93A1B3),
            PillInfoBg: Hex(0x1C2840),
            PillInfoFg: Hex(0x93C5FD),
            PillHighlightBg: Hex(0x222F1B),
            PillHighlightFg: Hex(0xBEF264)),

        // 8. Warm Charcoal (Soft Dark anti-smear; yellow Warning stays distinct from peach-orange Accent)
        new(
            Id: AppColorTheme.WarmCharcoal,
            DisplayName: "Warm Charcoal",
            Tagline: "Soft Dark · Peach Gold",
            IsDark: true,
            IsTrueBlack: false,
            Bg: Hex(0x131114),
            Sidebar: Hex(0x18151A),
            Card: Hex(0x1E1A20),
            ChipBg: Hex(0x252028),
            SurfaceHover: Hex(0x28222B),
            ButtonHoverBg: Hex(0x332C37),
            ButtonHoverBorder: Hex(0x4F4455),
            ButtonPressedBg: Hex(0x211D24),
            Border: Hex(0x2F2833),
            BorderBright: Hex(0x423847),
            TextPrimary: Hex(0xF2EDE8),
            TextSecondary: Hex(0xABA0A9),
            TextMuted: Hex(0x786D76),
            Accent: Hex(0xFB923C),
            AccentDim: Hex(0x382012),
            AccentSoftText: Hex(0xFDBA74),
            AccentButtonBg: Hex(0xF97316),
            AccentButtonHoverBg: Hex(0xFB923C),
            AccentButtonPressedBg: Hex(0xEA580C),
            AccentForeground: Hex(0x180B02),
            AccentSurfaceBg: Hex(0x271C19),
            AccentSurfaceBorder: Hex(0x523421),
            NavHoverBg: Hex(0x221E25),
            NavActiveBg: Hex(0x2D201B),
            ToggleOffBg: Hex(0x2D2731),
            ToggleOffBorder: Hex(0x443B4A),
            ToggleOffThumb: Hex(0xABA0A9),
            InputBg: Hex(0x171419),
            PopupBg: Hex(0x1E1A20),
            ComboHoverBg: Hex(0x2D242E),
            ComboSelectedBg: Hex(0x3D2618),
            ListBg: Hex(0x151217),
            SliderTrack: Hex(0x312A35),
            SliderThumbFill: Hex(0xF2EDE8),
            ScrollThumb: Hex(0x433A48),
            Warning: Hex(0xEAB308),
            WarningBg: Hex(0x27210A),
            WarningBorder: Hex(0xA16207),
            WarningText: Hex(0xFDE047),
            WarningSubtext: Hex(0xFEF08A),
            WarningButtonBg: Hex(0x322A0C),
            WarningButtonBorder: Hex(0xCA8A04),
            WarningButtonFg: Hex(0xFDE047),
            WarningButtonHoverBg: Hex(0x453910),
            Danger: Hex(0xEF4444),
            DangerBg: Hex(0x2D1517),
            DangerButtonBg: Hex(0x361719),
            DangerButtonBorder: Hex(0x991B1B),
            DangerButtonFg: Hex(0xFCA5A5),
            DangerButtonHoverBg: Hex(0x492023),
            PillNeutralBg: Hex(0x2C2630),
            PillNeutralFg: Hex(0xABA0A9),
            PillInfoBg: Hex(0x212438),
            PillInfoFg: Hex(0x93C5FD),
            PillHighlightBg: Hex(0x272C1A),
            PillHighlightFg: Hex(0xBEF264)),

        // 9. Soft Daylight (Low-glare light mode)
        new(
            Id: AppColorTheme.SoftDaylight,
            DisplayName: "Soft Daylight",
            Tagline: "Light · Low Glare",
            IsDark: false,
            IsTrueBlack: false,
            Bg: Hex(0xF1F3F6),
            Sidebar: Hex(0xE7EAEF),
            Card: Hex(0xFFFFFF),
            ChipBg: Hex(0xDDE2E9),
            SurfaceHover: Hex(0xE9EDF2),
            ButtonHoverBg: Hex(0xDFE5ED),
            ButtonHoverBorder: Hex(0x9CA7B8),
            ButtonPressedBg: Hex(0xD3DAE4),
            Border: Hex(0xD5DBE3),
            BorderBright: Hex(0xBCC5D2),
            TextPrimary: Hex(0x14181F),
            TextSecondary: Hex(0x525B6B),
            TextMuted: Hex(0x6D7788),
            Accent: Hex(0x047857),
            AccentDim: Hex(0xD1FAE5),
            AccentSoftText: Hex(0x065F46),
            AccentButtonBg: Hex(0x047857),
            AccentButtonHoverBg: Hex(0x065F46),
            AccentButtonPressedBg: Hex(0x064E3B),
            AccentForeground: Hex(0xFFFFFF),
            AccentSurfaceBg: Hex(0xE6F6EF),
            AccentSurfaceBorder: Hex(0x6EE7B7),
            NavHoverBg: Hex(0xDCE1E8),
            NavActiveBg: Hex(0xD6ECE3),
            ToggleOffBg: Hex(0xCBD2DC),
            ToggleOffBorder: Hex(0xAEB8C6),
            ToggleOffThumb: Hex(0xFFFFFF),
            InputBg: Hex(0xF8F9FB),
            PopupBg: Hex(0xFFFFFF),
            ComboHoverBg: Hex(0xEEF2F6),
            ComboSelectedBg: Hex(0xD6F0E5),
            ListBg: Hex(0xF8F9FB),
            SliderTrack: Hex(0xD2D8E2),
            SliderThumbFill: Hex(0xFFFFFF),
            ScrollThumb: Hex(0xB4BECC),
            Warning: Hex(0xD97706),
            WarningBg: Hex(0xFEF3C7),
            WarningBorder: Hex(0xF59E0B),
            WarningText: Hex(0x92400E),
            WarningSubtext: Hex(0x78350F),
            WarningButtonBg: Hex(0xFEF3C7),
            WarningButtonBorder: Hex(0xD97706),
            WarningButtonFg: Hex(0x92400E),
            WarningButtonHoverBg: Hex(0xFDE68A),
            Danger: Hex(0xDC2626),
            DangerBg: Hex(0xFEE2E2),
            DangerButtonBg: Hex(0xFEE2E2),
            DangerButtonBorder: Hex(0xDC2626),
            DangerButtonFg: Hex(0x991B1B),
            DangerButtonHoverBg: Hex(0xFECACA),
            PillNeutralBg: Hex(0xE5E9F0),
            PillNeutralFg: Hex(0x475569),
            PillInfoBg: Hex(0xDBEAFE),
            PillInfoFg: Hex(0x1E40AF),
            PillHighlightBg: Hex(0xECFCCB),
            PillHighlightFg: Hex(0x3F6212))
    ];

    public static AppThemePalette GetPalette(AppColorTheme theme)
    {
        foreach (var palette in AllThemes)
        {
            if (palette.Id == theme)
            {
                return palette;
            }
        }

        return AllThemes[0];
    }

    public static ResourceDictionary BuildResourceDictionary(AppThemePalette palette)
    {
        var dict = new ResourceDictionary
        {
            [PaletteMarkerKey] = true
        };

        SetPair(dict, "OledBg", palette.Bg);
        SetPair(dict, "OledSidebar", palette.Sidebar);
        SetPair(dict, "OledCard", palette.Card);
        SetPair(dict, "OledChipBg", palette.ChipBg);
        SetPair(dict, "OledSurfaceHover", palette.SurfaceHover);
        SetPair(dict, "OledButtonHoverBg", palette.ButtonHoverBg);
        SetPair(dict, "OledButtonHoverBorder", palette.ButtonHoverBorder);
        SetPair(dict, "OledButtonPressedBg", palette.ButtonPressedBg);
        SetPair(dict, "OledBorder", palette.Border);
        SetPair(dict, "OledBorderBright", palette.BorderBright);
        SetPair(dict, "OledTextPrimary", palette.TextPrimary);
        SetPair(dict, "OledTextSecondary", palette.TextSecondary);
        SetPair(dict, "OledTextMuted", palette.TextMuted);

        SetPair(dict, "OledAccent", palette.Accent);
        SetPair(dict, "OledAccentDim", palette.AccentDim);
        SetPair(dict, "OledAccentSoftText", palette.AccentSoftText);
        SetPair(dict, "OledAccentButtonBg", palette.AccentButtonBg);
        SetPair(dict, "OledAccentButtonHoverBg", palette.AccentButtonHoverBg);
        SetPair(dict, "OledAccentButtonPressedBg", palette.AccentButtonPressedBg);
        SetPair(dict, "OledAccentForeground", palette.AccentForeground);
        SetPair(dict, "OledAccentSurfaceBg", palette.AccentSurfaceBg);
        SetPair(dict, "OledAccentSurfaceBorder", palette.AccentSurfaceBorder);

        SetPair(dict, "OledNavHoverBg", palette.NavHoverBg);
        SetPair(dict, "OledNavActiveBg", palette.NavActiveBg);
        SetPair(dict, "OledToggleOffBg", palette.ToggleOffBg);
        SetPair(dict, "OledToggleOffBorder", palette.ToggleOffBorder);
        SetPair(dict, "OledToggleOffThumb", palette.ToggleOffThumb);
        SetPair(dict, "OledInputBg", palette.InputBg);
        SetPair(dict, "OledPopupBg", palette.PopupBg);
        SetPair(dict, "OledComboHoverBg", palette.ComboHoverBg);
        SetPair(dict, "OledComboSelectedBg", palette.ComboSelectedBg);
        SetPair(dict, "OledListBg", palette.ListBg);
        SetPair(dict, "OledSliderTrack", palette.SliderTrack);
        SetPair(dict, "OledSliderThumbFill", palette.SliderThumbFill);
        SetPair(dict, "OledScrollThumb", palette.ScrollThumb);

        SetPair(dict, "OledWarning", palette.Warning);
        SetPair(dict, "OledWarningBg", palette.WarningBg);
        SetPair(dict, "OledWarningBorder", palette.WarningBorder);
        SetPair(dict, "OledWarningText", palette.WarningText);
        SetPair(dict, "OledWarningSubtext", palette.WarningSubtext);
        SetPair(dict, "OledWarningButtonBg", palette.WarningButtonBg);
        SetPair(dict, "OledWarningButtonBorder", palette.WarningButtonBorder);
        SetPair(dict, "OledWarningButtonFg", palette.WarningButtonFg);
        SetPair(dict, "OledWarningButtonHoverBg", palette.WarningButtonHoverBg);

        SetPair(dict, "OledDanger", palette.Danger);
        SetPair(dict, "OledDangerBg", palette.DangerBg);
        SetPair(dict, "OledDangerButtonBg", palette.DangerButtonBg);
        SetPair(dict, "OledDangerButtonBorder", palette.DangerButtonBorder);
        SetPair(dict, "OledDangerButtonFg", palette.DangerButtonFg);
        SetPair(dict, "OledDangerButtonHoverBg", palette.DangerButtonHoverBg);

        SetPair(dict, "OledPillNeutralBg", palette.PillNeutralBg);
        SetPair(dict, "OledPillNeutralFg", palette.PillNeutralFg);
        SetPair(dict, "OledPillInfoBg", palette.PillInfoBg);
        SetPair(dict, "OledPillInfoFg", palette.PillInfoFg);
        SetPair(dict, "OledPillHighlightBg", palette.PillHighlightBg);
        SetPair(dict, "OledPillHighlightFg", palette.PillHighlightFg);

        return dict;
    }

    public static AppThemePalette ApplyThemeToResources(ResourceDictionary targetResources, AppColorTheme theme)
    {
        var palette = GetPalette(theme);
        var newDict = BuildResourceDictionary(palette);

        int existingIndex = -1;
        for (int i = 0; i < targetResources.MergedDictionaries.Count; i++)
        {
            var dict = targetResources.MergedDictionaries[i];
            if (dict.Contains(PaletteMarkerKey) ||
                (dict.Source?.OriginalString?.EndsWith(DefaultPaletteFileName, StringComparison.OrdinalIgnoreCase) == true))
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            // Swap in-place so resource keys are never transiently absent during live updates.
            targetResources.MergedDictionaries[existingIndex] = newDict;
        }
        else
        {
            targetResources.MergedDictionaries.Insert(0, newDict);
        }

        return palette;
    }

    public static AppThemePalette ApplyTheme(Application app, AppColorTheme theme) =>
        ApplyThemeToResources(app.Resources, theme);

    private static void SetPair(ResourceDictionary dict, string prefix, Color color)
    {
        dict[$"{prefix}Color"] = color;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        dict[$"{prefix}Brush"] = brush;
    }

    private static Color Hex(int rgb) =>
        Color.FromRgb((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
}
