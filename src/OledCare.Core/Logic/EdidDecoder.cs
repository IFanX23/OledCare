namespace OledCare.Core.Logic;

public static class EdidDecoder
{
    private static readonly string[] KnownOledNameTokens =
    [
        "OLED", "AMOLED", "QD-OLED", "WOLED", "ATNA"
    ];

    private static readonly HashSet<string> KnownOledLaptopVendors = new(StringComparer.OrdinalIgnoreCase)
    {
        "SDC" // Samsung Display Corp (primary laptop eDP OLED supplier)
    };

    /// <summary>
    /// Decodes DISPLAYCONFIG_TARGET_DEVICE_NAME.edidManufactureId, which stores
    /// raw big-endian EDID PNP bytes inside a little-endian ushort.
    /// Example: 0x834C -> swapped 0x4C83 -> "SDC".
    /// </summary>
    public static string DecodeManufacturer(ushort rawEdidManufactureId)
    {
        if (rawEdidManufactureId == 0)
        {
            return "UNK";
        }

        ushort swapped = (ushort)((rawEdidManufactureId >> 8) | (rawEdidManufactureId << 8));
        char c1 = (char)('@' + ((swapped >> 10) & 0x1F));
        char c2 = (char)('@' + ((swapped >> 5) & 0x1F));
        char c3 = (char)('@' + (swapped & 0x1F));

        if (IsAsciiUpper(c1) && IsAsciiUpper(c2) && IsAsciiUpper(c3))
        {
            return new string([c1, c2, c3]);
        }

        return "UNK";
    }

    public static bool IsKnownOledLaptopVendor(string? manufacturer) =>
        !string.IsNullOrWhiteSpace(manufacturer) && KnownOledLaptopVendors.Contains(manufacturer);

    public static bool IsLikelyOled(
        string? manufacturer,
        string? friendlyName,
        string? devicePath,
        bool isInternal)
    {
        string combined = $"{friendlyName} {devicePath}";
        foreach (string token in KnownOledNameTokens)
        {
            if (combined.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // Samsung Display internal eDP panels in laptops are predominantly OLED;
        // external displays only match if their name/path explicitly signals OLED.
        return isInternal && IsKnownOledLaptopVendor(manufacturer);
    }

    private static bool IsAsciiUpper(char c) => c is >= 'A' and <= 'Z';
}
