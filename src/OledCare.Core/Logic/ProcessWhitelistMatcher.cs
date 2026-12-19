namespace OledCare.Core.Logic;

public static class ProcessWhitelistMatcher
{
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string trimmed = raw.Trim().Trim('"');
        string fileName = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return string.Empty;
        }

        if (fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName[..^4];
        }

        return fileName.Trim().ToLowerInvariant();
    }

    public static bool IsWhitelisted(string? processName, IEnumerable<string>? whitelist)
    {
        if (whitelist is null)
        {
            return false;
        }

        string target = Normalize(processName);
        if (string.IsNullOrEmpty(target))
        {
            return false;
        }

        foreach (string entry in whitelist)
        {
            if (string.Equals(target, Normalize(entry), StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
