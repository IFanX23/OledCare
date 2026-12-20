using System.Text.Json;
using System.Text.Json.Serialization;

namespace OledCare.Core.Storage;

public static class JsonFileStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OledCare");

    public static string SettingsPath(string? dataDirectory = null) =>
        Path.Combine(dataDirectory ?? DefaultDataDirectory, "settings.json");

    public static string UsageStatsPath(string? dataDirectory = null) =>
        Path.Combine(dataDirectory ?? DefaultDataDirectory, "usage_stats.json");

    public static string OriginalWindowsStatePath(string? dataDirectory = null) =>
        Path.Combine(dataDirectory ?? DefaultDataDirectory, "original_windows_state.json");

    public static string BlackWallpaperPath(string? dataDirectory = null) =>
        Path.Combine(dataDirectory ?? DefaultDataDirectory, "oled_black.bmp");

    public static T Load<T>(string path, Func<T> fallbackFactory)
    {
        try
        {
            if (!File.Exists(path))
            {
                return fallbackFactory();
            }

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return fallbackFactory();
            }

            T? value = JsonSerializer.Deserialize<T>(json, SerializerOptions);
            return value is null ? fallbackFactory() : value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return fallbackFactory();
        }
    }

    public static bool TrySaveAtomic<T>(string path, T value, out string? errorMessage, int maxAttempts = 3)
    {
        int attempts = Math.Max(1, maxAttempts);
        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                SaveAtomic(path, value);
                errorMessage = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < attempts)
                {
                    Thread.Sleep(25 * attempt);
                }
                else
                {
                    errorMessage = ex.Message;
                    return false;
                }
            }
        }

        errorMessage = "Save failed.";
        return false;
    }

    public static void SaveAtomic<T>(string path, T value)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = $"{path}.tmp.{Guid.NewGuid():N}";
        string json = JsonSerializer.Serialize(value, SerializerOptions);

        try
        {
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }
}
