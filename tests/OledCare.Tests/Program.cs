using System.IO;
using OledCare.App.Services;
using OledCare.Core.Logic;
using OledCare.Core.Models;
using OledCare.Core.Storage;

namespace OledCare.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.WriteLine("OledCare Test Suite & Read-Only Live API Smoke Checks");
        Console.WriteLine("=====================================================");

        RunTest("EdidDecoder manufacturer vectors & OLED heuristic", TestEdidDecoder);
        RunTest("WearCalculator stress factor, reminders & auto-reset", TestWearCalculator);
        RunTest("IdleStateMachine AC/Battery transitions & pause overrides", TestIdleStateMachine);
        RunTest("PixelShiftCalculator 8-step orbit, negative coords & restore", TestPixelShiftCalculator);
        RunTest("ProcessWhitelistMatcher normalization & matching", TestProcessWhitelistMatcher);
        RunTest("JsonFileStore atomic round-trip & corrupt JSON recovery", TestJsonFileStore);
        RunTest("UsageStatsData accumulation, 7-day padding & pruning", TestUsageStats);
        RunTest("StaticUiGuardService black BMP (822B) & snapshot immutability", TestStaticUiGuardIsolated);

        Console.WriteLine();
        Console.WriteLine("Live Read-Only Windows API Smoke Checks:");
        Console.WriteLine("----------------------------------------");

        RunTest("DisplayDiscoveryService live monitor enumeration", SmokeTestDisplays);
        RunTest("AudioActivityService live COM session enumeration", SmokeTestAudio);
        RunTest("SystemActivityService power, foreground & fullscreen checks", SmokeTestSystemActivity);
        RunTest("BrightnessService graceful WMI/DDC probe", SmokeTestBrightness);

        Console.WriteLine();
        Console.WriteLine($"Summary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void RunTest(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}");
            Console.WriteLine($"       {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void AssertApprox(double actual, double expected, double tol, string message)
    {
        if (Math.Abs(actual - expected) > tol)
        {
            throw new InvalidOperationException($"{message} (expected {expected:0.####}, got {actual:0.####})");
        }
    }

    private static void TestEdidDecoder()
    {
        Assert(EdidDecoder.DecodeManufacturer(0x834C) == "SDC", "0x834C must decode to SDC");
        Assert(EdidDecoder.DecodeManufacturer(0xE430) == "LGD", "0xE430 must decode to LGD");
        Assert(EdidDecoder.DecodeManufacturer(0xE509) == "BOE", "0xE509 must decode to BOE");
        Assert(EdidDecoder.DecodeManufacturer(0xAC10) == "DEL", "0xAC10 must decode to DEL");
        Assert(EdidDecoder.DecodeManufacturer(0x0000) == "UNK", "0x0000 must decode to UNK");

        Assert(EdidDecoder.IsLikelyOled("SDC", "ATNA56YX03", "", isInternal: true), "Internal SDC panel should be likely OLED");
        Assert(EdidDecoder.IsLikelyOled("DEL", "DELL AW3423DW OLED", "", isInternal: false), "Name containing OLED should match");
        Assert(!EdidDecoder.IsLikelyOled("DEL", "DELL U2723QE", "", isInternal: false), "External IPS monitor should not match OLED");
        Assert(!EdidDecoder.IsLikelyOled("SDC", "External Monitor", "", isInternal: false), "External SDC without OLED token should not auto-flag");
    }

    private static void TestWearCalculator()
    {
        AssertApprox(WearCalculator.ComputeStressFactor(100), 1.0, 1e-6, "100% brightness stress factor");
        AssertApprox(WearCalculator.ComputeStressFactor(50), Math.Pow(0.5, 1.5), 1e-6, "50% brightness stress factor");
        AssertApprox(WearCalculator.ComputeStressFactor(0), Math.Pow(0.1, 1.5), 1e-6, "0% must clamp to 10%");
        AssertApprox(WearCalculator.ComputeStressFactor(150), 1.0, 1e-6, "150% must clamp to 100%");
        AssertApprox(WearCalculator.ComputeEffectiveMinutes(60, 100), 60.0, 1e-6, "60 min at 100%");

        DateTime now = DateTime.UtcNow;
        Assert(WearCalculator.IsRestReminderDue(240, 4.0, now, null), "240 min should trigger 4h reminder");
        Assert(!WearCalculator.IsRestReminderDue(239.9, 4.0, now, null), "239.9 min should not trigger 4h reminder");
        Assert(!WearCalculator.IsRestReminderDue(300, 4.0, now, now.AddMinutes(15)), "Snoozed reminder must stay suppressed");
        Assert(WearCalculator.ShouldAutoResetCycle(600, 10), "600s rest should reset 10m cycle");
        Assert(!WearCalculator.ShouldAutoResetCycle(599, 10), "599s rest should not reset 10m cycle");
    }

    private static void TestIdleStateMachine()
    {
        var ac = PowerProfileSettings.CreateDefaultAc(); // Dim 180, Blackout 420
        var bat = PowerProfileSettings.CreateDefaultBattery(); // Dim 90, Blackout 210

        Assert(IdleStateMachine.Evaluate(0, ac, PauseReason.None).Stage == IdleStage.Active, "AC 0s Active");
        Assert(IdleStateMachine.Evaluate(179, ac, PauseReason.None).Stage == IdleStage.Active, "AC 179s Active");
        var dim = IdleStateMachine.Evaluate(180, ac, PauseReason.None);
        Assert(dim.Stage == IdleStage.Dimmed && Math.Abs(dim.TargetOpacity - ac.DimOpacity) < 1e-6, "AC 180s Dimmed");
        Assert(IdleStateMachine.Evaluate(420, ac, PauseReason.None).Stage == IdleStage.Blackout, "AC 420s Blackout");

        Assert(IdleStateMachine.Evaluate(90, bat, PauseReason.None).Stage == IdleStage.Dimmed, "Battery 90s Dimmed");
        Assert(IdleStateMachine.Evaluate(210, bat, PauseReason.None).Stage == IdleStage.Blackout, "Battery 210s Blackout");

        // Pause override
        Assert(IdleStateMachine.Evaluate(999, ac, PauseReason.FullscreenApp).Stage == IdleStage.Active, "Fullscreen pause forces Active");
        Assert(IdleStateMachine.Evaluate(999, ac, PauseReason.MediaOrCall).Stage == IdleStage.Active, "Media pause forces Active");

        // Dim disabled -> jump straight to blackout
        var noDim = new PowerProfileSettings { DimDelaySeconds = 0, BlackoutDelaySeconds = 120, DimOpacity = 0.5 };
        Assert(IdleStateMachine.Evaluate(60, noDim, PauseReason.None).Stage == IdleStage.Active, "NoDim 60s Active");
        Assert(IdleStateMachine.Evaluate(120, noDim, PauseReason.None).Stage == IdleStage.Blackout, "NoDim 120s Blackout");
    }

    private static void TestPixelShiftCalculator()
    {
        // Negative-coordinate secondary monitor matching live desktop setup (X=-1440, Y=-619, W=1440, H=2560).
        var negWorkArea = new RectInt(-1440, -619, 0, 1941);
        var initial = new RectInt(-1200, -400, -400, 300);

        int dx = 0, dy = 0;
        RectInt cur = initial;
        for (int step = 0; step < PixelShiftCalculator.OrbitStepCount; step++)
        {
            var res = PixelShiftCalculator.ComputeNextShift(cur, dx, dy, step, 2, negWorkArea);
            Assert(res.ShouldMove || step == 0, $"Step {step} should compute valid orbit shift");
            Assert(res.TargetRect.Left >= negWorkArea.Left && res.TargetRect.Right <= negWorkArea.Right, "Clamped X inside negative workArea");
            Assert(res.TargetRect.Top >= negWorkArea.Top && res.TargetRect.Bottom <= negWorkArea.Bottom, "Clamped Y inside negative workArea");
            cur = res.TargetRect;
            dx = res.NewAppliedDx;
            dy = res.NewAppliedDy;
        }

        RectInt restored = PixelShiftCalculator.ComputeRestoreRect(cur, dx, dy);
        Assert(restored == initial, $"Restore must match exact initial rect {initial}, got {restored}");

        // Edge clamp check right on Left=negWorkArea.Left
        var flushLeft = new RectInt(-1440, -300, -940, 100);
        var clampedLeft = PixelShiftCalculator.ComputeNextShift(flushLeft, 0, 0, 4, 3, negWorkArea); // (-3, 0)
        Assert(clampedLeft.TargetRect.Left == negWorkArea.Left, "Left edge must not shift off monitor");

        // Oversized window must be skipped
        var full = new RectInt(-1440, -619, 0, 1941);
        var skip = PixelShiftCalculator.ComputeNextShift(full, 0, 0, 0, 2, negWorkArea);
        Assert(!skip.ShouldMove, "Full-workArea window must not shift");
    }

    private static void TestProcessWhitelistMatcher()
    {
        string[] list = ["OBS64.EXE", @"C:\Apps\mpv.exe", "  blender  "];
        Assert(ProcessWhitelistMatcher.IsWhitelisted("obs64", list), "Case-insensitive match");
        Assert(ProcessWhitelistMatcher.IsWhitelisted(@"D:\Tools\MPV.exe", list), "Path and .exe stripped");
        Assert(ProcessWhitelistMatcher.IsWhitelisted("Blender.exe", list), "Whitespace trimmed");
        Assert(!ProcessWhitelistMatcher.IsWhitelisted("notepad", list), "Non-whitelisted app must not match");
    }

    private static void TestJsonFileStore()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"OledCareTest_{Guid.NewGuid():N}");
        try
        {
            string path = Path.Combine(tempDir, "settings.json");
            var original = AppSettings.CreateDefault();
            original.FocusDimEnabled = true;
            original.AcProfile.DimDelaySeconds = 240;
            original.ProcessWhitelist.Add("mpv");

            JsonFileStore.SaveAtomic(path, original);
            var loaded = JsonFileStore.Load(path, AppSettings.CreateDefault);
            Assert(loaded.FocusDimEnabled, "Round-trip FocusDimEnabled");
            Assert(loaded.AcProfile.DimDelaySeconds == 240, "Round-trip DimDelaySeconds");
            Assert(loaded.ProcessWhitelist.Contains("mpv"), "Round-trip ProcessWhitelist");

            // Corrupt JSON recovery
            File.WriteAllText(path, "{ broken json !!!");
            var recovered = JsonFileStore.Load(path, AppSettings.CreateDefault);
            Assert(recovered.ProtectionEnabled, "Corrupt JSON must fall back cleanly");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void TestUsageStats()
    {
        var rec = new DisplayUsageRecord { HardwareId = "TEST", DisplayName = "Test Panel" };
        DateTime today = new(2026, 12, 19, 12, 0, 0);
        rec.AddActiveMinutes(10.0, 100, today);
        rec.AddActiveMinutes(10.0, 50, today);
        AssertApprox(rec.TotalActiveMinutes, 20.0, 1e-6, "TotalActiveMinutes");
        Assert(rec.TotalEffectiveWearMinutes < rec.TotalActiveMinutes, "50% brightness must reduce effective wear");

        var sevenDays = rec.GetLastNDays(7, today);
        Assert(sevenDays.Count == 7, "7-day history must return 7 entries");
        AssertApprox(sevenDays[^1].ActiveMinutes, 20.0, 1e-6, "Today entry matches accumulated minutes");

        rec.AddActiveMinutes(5.0, 80, today.AddDays(-40));
        rec.PruneHistory(today);
        Assert(rec.DailyHistory.Count == 1, "Entries older than 30 days must be pruned");
    }

    private static void TestStaticUiGuardIsolated()
    {
        // Strictly isolated in temp directory — NEVER modifies live Windows settings.
        string tempDir = Path.Combine(Path.GetTempPath(), $"OledCareGuardTest_{Guid.NewGuid():N}");
        try
        {
            var service = new StaticUiGuardService(tempDir);
            StaticUiGuardService.GenerateBlackBmp(service.BlackWallpaperPath);

            Assert(File.Exists(service.BlackWallpaperPath), "oled_black.bmp must be generated");
            byte[] bmp = File.ReadAllBytes(service.BlackWallpaperPath);
            Assert(bmp.Length == 822, $"16x16 24-bit BMP must be exactly 822 bytes (got {bmp.Length})");
            Assert(bmp[0] == (byte)'B' && bmp[1] == (byte)'M', "BMP magic signature");
            Assert(BitConverter.ToInt32(bmp, 18) == 16 && BitConverter.ToInt32(bmp, 22) == 16, "BMP dimensions 16x16");
            Assert(BitConverter.ToInt16(bmp, 28) == 24, "BMP bit depth 24");
            for (int i = 54; i < bmp.Length; i++)
            {
                Assert(bmp[i] == 0, "Every pixel byte must be 0x00 (#000000)");
            }

            // Snapshot immutability: writing a sentinel snapshot first must NEVER be overwritten by EnsureOriginalSnapshot().
            var sentinel = new OriginalWindowsState
            {
                WallpaperPath = @"C:\Sentinel\Original.png",
                AppsUseLightTheme = 1,
                SystemUsesLightTheme = 1
            };
            JsonFileStore.SaveAtomic(service.SnapshotPath, sentinel);
            var afterEnsure = service.EnsureOriginalSnapshot();
            Assert(afterEnsure.WallpaperPath == @"C:\Sentinel\Original.png", "Existing snapshot must never be overwritten");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void SmokeTestDisplays()
    {
        using var discovery = new DisplayDiscoveryService();
        var displays = discovery.DiscoverDisplays();
        Assert(displays.Count >= 1, "At least 1 active display must be detected");
        foreach (var d in displays)
        {
            Assert(d.Bounds.Width > 0 && d.Bounds.Height > 0, $"Invalid bounds on {d.DeviceName}: {d.Bounds}");
            Console.WriteLine($"       Found {d.DeviceName} \"{d.DisplayTitle}\" EDID={d.EdidManufacturer} Internal={d.IsInternal} Bounds={d.Bounds} DPI={d.DpiScale:0.##}");
        }
    }

    private static void SmokeTestAudio()
    {
        var audio = new AudioActivityService();
        var sessions = audio.GetActiveAudioSessions();
        Console.WriteLine($"       Active non-system audio sessions: {sessions.Count}");
    }

    private static void SmokeTestSystemActivity()
    {
        var sys = new SystemActivityService();
        var power = sys.GetPowerStatus();
        bool dispReq = sys.IsDisplayRequired();
        var fg = sys.GetForegroundWindowInfo();
        Console.WriteLine($"       Power: {(power.IsOnBattery ? "Battery" : "AC")} {power.BatteryPercent}% | ES_DISPLAY_REQUIRED={dispReq} | FG={fg.ProcessName}");

        using var discovery = new DisplayDiscoveryService();
        foreach (var d in discovery.DiscoverDisplays())
        {
            bool fs = sys.IsFullscreenOnMonitor(d, out string app);
            Console.WriteLine($"       Fullscreen on {d.DeviceName}: {fs} ({app})");
        }
    }

    private static void SmokeTestBrightness()
    {
        using var discovery = new DisplayDiscoveryService();
        var displays = discovery.DiscoverDisplays();
        var brightness = new BrightnessService();
        brightness.ProbeAllDisplaysAsync(displays).GetAwaiter().GetResult();
        foreach (var d in displays)
        {
            Console.WriteLine($"       Brightness {d.DeviceName}: Supported={d.HardwareBrightnessSupported} Value={d.CurrentHardwareBrightness?.ToString() ?? "N/A"}");
        }
    }
}
