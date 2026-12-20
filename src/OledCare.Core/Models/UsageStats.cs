using OledCare.Core.Logic;

namespace OledCare.Core.Models;

public sealed class DailyUsageEntry
{
    public string DateKey { get; set; } = string.Empty;
    public double ActiveMinutes { get; set; }
    public double EffectiveWearMinutes { get; set; }
}

public sealed class DisplayUsageRecord
{
    public string HardwareId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public double TotalActiveMinutes { get; set; }
    public double TotalEffectiveWearMinutes { get; set; }
    public double CurrentCycleActiveMinutes { get; set; }
    public double CurrentCycleEffectiveMinutes { get; set; }
    public DateTime LastRestUtc { get; set; } = DateTime.UtcNow;
    public List<DailyUsageEntry> DailyHistory { get; set; } = [];

    public void AddActiveMinutes(double deltaMinutes, int brightnessPercent, DateTime localNow)
    {
        if (deltaMinutes <= 0 || double.IsNaN(deltaMinutes) || double.IsInfinity(deltaMinutes))
        {
            return;
        }

        double effective = WearCalculator.ComputeEffectiveMinutes(deltaMinutes, brightnessPercent);
        TotalActiveMinutes += deltaMinutes;
        TotalEffectiveWearMinutes += effective;
        CurrentCycleActiveMinutes += deltaMinutes;
        CurrentCycleEffectiveMinutes += effective;

        string todayKey = localNow.ToString("yyyy-MM-dd");
        DailyUsageEntry? entry = DailyHistory.FirstOrDefault(e => e.DateKey == todayKey);
        if (entry is null)
        {
            entry = new DailyUsageEntry { DateKey = todayKey };
            DailyHistory.Add(entry);
        }

        entry.ActiveMinutes += deltaMinutes;
        entry.EffectiveWearMinutes += effective;
        PruneHistory(localNow.Date);
    }

    public void ResetCycle(DateTime utcNow)
    {
        CurrentCycleActiveMinutes = 0;
        CurrentCycleEffectiveMinutes = 0;
        LastRestUtc = utcNow;
    }

    public IReadOnlyList<DailyUsageEntry> GetLastNDays(int days, DateTime localToday)
    {
        if (days <= 0)
        {
            return [];
        }

        var map = new Dictionary<string, DailyUsageEntry>(StringComparer.Ordinal);
        foreach (var item in DailyHistory)
        {
            if (string.IsNullOrWhiteSpace(item.DateKey))
            {
                continue;
            }

            if (map.TryGetValue(item.DateKey, out var agg))
            {
                agg.ActiveMinutes += item.ActiveMinutes;
                agg.EffectiveWearMinutes += item.EffectiveWearMinutes;
            }
            else
            {
                map[item.DateKey] = new DailyUsageEntry
                {
                    DateKey = item.DateKey,
                    ActiveMinutes = item.ActiveMinutes,
                    EffectiveWearMinutes = item.EffectiveWearMinutes
                };
            }
        }
        var result = new List<DailyUsageEntry>(days);
        for (int i = days - 1; i >= 0; i--)
        {
            string key = localToday.Date.AddDays(-i).ToString("yyyy-MM-dd");
            if (map.TryGetValue(key, out var existing))
            {
                result.Add(new DailyUsageEntry
                {
                    DateKey = existing.DateKey,
                    ActiveMinutes = existing.ActiveMinutes,
                    EffectiveWearMinutes = existing.EffectiveWearMinutes
                });
            }
            else
            {
                result.Add(new DailyUsageEntry { DateKey = key });
            }
        }

        return result;
    }

    public void PruneHistory(DateTime localToday)
    {
        string cutoff = localToday.Date.AddDays(-29).ToString("yyyy-MM-dd");
        DailyHistory.RemoveAll(e => string.CompareOrdinal(e.DateKey, cutoff) < 0);
        DailyHistory.Sort((a, b) => string.CompareOrdinal(a.DateKey, b.DateKey));
    }
}

public sealed class UsageStatsData
{
    public Dictionary<string, DisplayUsageRecord> Displays { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public DisplayUsageRecord GetOrCreate(string hardwareId, string displayName)
    {
        if (!Displays.TryGetValue(hardwareId, out var record))
        {
            record = new DisplayUsageRecord
            {
                HardwareId = hardwareId,
                DisplayName = displayName,
                LastRestUtc = DateTime.UtcNow
            };
            Displays[hardwareId] = record;
        }
        else if (!string.IsNullOrWhiteSpace(displayName))
        {
            record.DisplayName = displayName;
        }

        return record;
    }
}
