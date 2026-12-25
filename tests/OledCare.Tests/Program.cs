using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OledCare.App.Controls;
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
        RunTest("ProtectionOrchestrator hardware dim target transitions", TestHardwareDimTargetResolution);
        RunTest("BrightnessService Dimmed -> Blackout -> Restore (WMI)", TestBrightnessDimToBlackoutAndRestoreWmi);
        RunTest("BrightnessService Dimmed -> Blackout -> Restore (DDC)", TestBrightnessDimToBlackoutAndRestoreDdc);
        RunTest("BrightnessService async dim/restore race (aborts stale probe)", TestBrightnessDimRestoreProbeRace);
        RunTest("BrightnessService async dim/restoreAll race (aborts & serializes)", TestBrightnessDimRestoreAllRace);
        RunTest("BrightnessService dim/blackout race (stale dim cannot override 0%)", TestBrightnessDimBlackoutRace);
        RunTest("BrightnessService failed dim does not save original", TestBrightnessFailedDimDoesNotSaveOriginal);
        RunTest("JsonFileStore TrySaveAtomic success & locked-file recovery", TestJsonFileStoreTrySaveAtomic);
        RunTest("SystemActivityService fullscreen & occlusion classification", TestFullscreenCandidateClassification);
        RunTest("PixelShiftService actual delta avoids baseline drift", TestPixelShiftDriftAndDedupe);
        RunTest("InputActivityTracker jitter filtering & concurrent wake", TestInputActivityTrackerJitterAndWake);
        RunTest("StaticUiGuardService RGB COLORREF parsing", TestStaticUiGuardRgbParsing);
        RunTest("DisplayDiscoveryService cloned target selection", TestDisplayDiscoveryClonedTargetSelection);
        RunTest("BrightnessService refresh updates undimmed & skips dimmed", TestBrightnessServiceRefreshUndimmed);
        RunTest("ProtectionOrchestrator pause precedence & short-circuit", TestOrchestratorPausePrecedence);
        RunTest("HardwareDimController transition, percent change & lock", TestOrchestratorHardwareDimSequencing);
        RunTest("ProtectionOrchestrator rest-cycle & display-off accounting", TestOrchestratorRestCycleAndDisplayOff);
        RunTest("ThemeManager palettes, contrast, keys & live resource swap", TestColorThemesAndPalettes);
        RunTest("ProtectionOrchestrator IsProtectionActive state matrix", TestProtectionActiveStateMatrix);
        RunTest("OledCareIconRenderer surfaces, DPI & ICO frames", TestOledCareIconRenderer);
        RunTest("OledCareIconView surface switching, theme palettes & layer state", TestOledCareIconView);
        RunTest("StartupCommandLogic args, paths & StartupApproved decoding", TestStartupCommandLogic);
        RunTest("StartupService lifecycle, Task Manager block & path repair", TestStartupServiceLifecycleAndReconcile);
        RunTest("AppSettings legacy startup JSON backward compatibility", TestStartupSettingsBackwardCompatibility);

        Console.WriteLine();
        Console.WriteLine("Live Read-Only Windows API Smoke Checks:");
        Console.WriteLine("----------------------------------------");

        RunTest("DisplayDiscoveryService live monitor enumeration", SmokeTestDisplays);
        RunTest("AudioActivityService live COM session enumeration", SmokeTestAudio);
        RunTest("SystemActivityService power, foreground & fullscreen checks", SmokeTestSystemActivity);
        RunTest("BrightnessService graceful WMI/DDC probe", SmokeTestBrightness);
        RunTest("StartupService read-only HKCU Run status check", SmokeTestStartupStatus);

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
        Assert(!EdidDecoder.IsLikelyOled("SDC", "LTN156HL01", @"\\?\DISPLAY#SDC324C#4&1234", isInternal: true), "Internal SDC LCD without ATNA/OLED token must not auto-flag");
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
            original.ColorTheme = AppColorTheme.OledAmethyst;

            JsonFileStore.SaveAtomic(path, original);
            var loaded = JsonFileStore.Load(path, AppSettings.CreateDefault);
            Assert(loaded.FocusDimEnabled, "Round-trip FocusDimEnabled");
            Assert(loaded.AcProfile.DimDelaySeconds == 240, "Round-trip DimDelaySeconds");
            Assert(loaded.ProcessWhitelist.Contains("mpv"), "Round-trip ProcessWhitelist");
            Assert(loaded.ColorTheme == AppColorTheme.OledAmethyst, "Round-trip ColorTheme");

            // Legacy JSON without ColorTheme must default to OledEmerald
            File.WriteAllText(path, """{ "ProtectionEnabled": true }""");
            var legacy = JsonFileStore.Load(path, AppSettings.CreateDefault);
            Assert(legacy.ColorTheme == AppColorTheme.OledEmerald, "Legacy JSON without ColorTheme must default to OledEmerald");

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

        // Duplicate DateKey entries must aggregate instead of throwing.
        string dupKey = today.ToString("yyyy-MM-dd");
        rec.DailyHistory.Add(new DailyUsageEntry { DateKey = dupKey, ActiveMinutes = 15.0, EffectiveWearMinutes = 10.0 });
        rec.DailyHistory.Add(new DailyUsageEntry { DateKey = "", ActiveMinutes = 99.0, EffectiveWearMinutes = 99.0 });
        var aggregated = rec.GetLastNDays(7, today);
        AssertApprox(aggregated[^1].ActiveMinutes, 35.0, 1e-6, "Duplicate DateKey ActiveMinutes must sum");
        Assert(aggregated[^1].EffectiveWearMinutes > 10.0, "Duplicate DateKey EffectiveWearMinutes must sum");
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

    private static DisplayInfo CreateInternalDisplay(string id = "INT-1") => new()
    {
        HardwareId = id,
        DeviceName = @"\\.\DISPLAY1",
        IsInternal = true,
        MonitorHandle = 101,
        HardwareBrightnessSupported = true,
        CurrentHardwareBrightness = 80
    };

    private static DisplayInfo CreateExternalDisplay(string id = "EXT-1", nint handle = 202) => new()
    {
        HardwareId = id,
        DeviceName = @"\\.\DISPLAY2",
        IsInternal = false,
        MonitorHandle = handle,
        HardwareBrightnessSupported = true,
        CurrentHardwareBrightness = 80
    };

    private static void TestHardwareDimTargetResolution()
    {
        var enabled = new PowerProfileSettings
        {
            HardwareBacklightDimEnabled = true,
            HardwareBacklightDimPercent = 15
        };

        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(enabled, true, IdleStage.Active) is null, "Active must return null");
        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(enabled, true, IdleStage.Dimmed) == 15, "Dimmed must return configured percent");
        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(enabled, true, IdleStage.Blackout) == 0, "Blackout must return 0");

        var disabled = new PowerProfileSettings
        {
            HardwareBacklightDimEnabled = false,
            HardwareBacklightDimPercent = 15
        };
        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(disabled, true, IdleStage.Dimmed) is null, "Disabled dim must return null");
        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(disabled, true, IdleStage.Blackout) is null, "Disabled blackout must return null");
        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(enabled, false, IdleStage.Blackout) is null, "Unsupported display must return null");

        var outOfRangeLow = new PowerProfileSettings { HardwareBacklightDimEnabled = true, HardwareBacklightDimPercent = -10 };
        var outOfRangeHigh = new PowerProfileSettings { HardwareBacklightDimEnabled = true, HardwareBacklightDimPercent = 150 };
        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(outOfRangeLow, true, IdleStage.Dimmed) == 0, "Negative percent must clamp to 0");
        Assert(ProtectionOrchestrator.ResolveHardwareDimTarget(outOfRangeHigh, true, IdleStage.Dimmed) == 100, "Percent > 100 must clamp to 100");
    }

    private static void TestBrightnessDimToBlackoutAndRestoreWmi()
    {
        int getCalls = 0;
        var setCalls = new List<int>();
        var backend = new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () =>
            {
                Interlocked.Increment(ref getCalls);
                return 80;
            },
            SetWmiBrightness: level =>
            {
                lock (setCalls) setCalls.Add(level);
                return true;
            },
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = current = max = 0;
                return false;
            },
            SetDdcBrightness: (_, _) => false);

        var service = new BrightnessService(backend);
        var display = CreateInternalDisplay();

        service.DimDisplayAsync(display, 15).GetAwaiter().GetResult();
        Assert(display.CurrentHardwareBrightness == 15, "After Dim(15), brightness must be 15");

        service.DimDisplayAsync(display, 0).GetAwaiter().GetResult();
        Assert(display.CurrentHardwareBrightness == 0, "After Blackout Dim(0), brightness must be 0");
        Assert(getCalls == 1, $"Expected single original probe, got {getCalls}");

        service.RestoreDisplayAsync(display).GetAwaiter().GetResult();
        Assert(display.CurrentHardwareBrightness == 80, "After Restore, brightness must return to 80");
        Assert(setCalls.SequenceEqual([15, 0, 80]), $"Unexpected WMI set sequence: [{string.Join(", ", setCalls)}]");
    }

    private static void TestBrightnessDimToBlackoutAndRestoreDdc()
    {
        int getCalls = 0;
        var setCalls = new List<uint>();
        var backend = new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () => null,
            SetWmiBrightness: _ => false,
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                Interlocked.Increment(ref getCalls);
                min = 10;
                current = 90; // 80% of [10..110]
                max = 110;
                return true;
            },
            SetDdcBrightness: (_, raw) =>
            {
                lock (setCalls) setCalls.Add(raw);
                return true;
            });

        var service = new BrightnessService(backend);
        var display = CreateExternalDisplay();

        service.DimDisplayAsync(display, 15).GetAwaiter().GetResult();
        Assert(display.CurrentHardwareBrightness == 15, "DDC Dim(15) brightness mismatch");

        service.DimDisplayAsync(display, 0).GetAwaiter().GetResult();
        Assert(display.CurrentHardwareBrightness == 0, "DDC Blackout Dim(0) brightness mismatch");
        Assert(getCalls == 1, $"Expected single DDC original probe, got {getCalls}");

        service.RestoreDisplayAsync(display).GetAwaiter().GetResult();
        Assert(display.CurrentHardwareBrightness == 80, "DDC Restore brightness mismatch");
        Assert(setCalls.SequenceEqual([25u, 10u, 90u]), $"Unexpected DDC set sequence: [{string.Join(", ", setCalls)}]");
    }

    private static void TestBrightnessDimRestoreProbeRace()
    {
        using var enteredGet = new ManualResetEventSlim(false);
        using var releaseGet = new ManualResetEventSlim(false);
        var setCalls = new List<int>();
        var backend = new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () =>
            {
                enteredGet.Set();
                Assert(releaseGet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release WMI probe");
                return 80;
            },
            SetWmiBrightness: level =>
            {
                lock (setCalls) setCalls.Add(level);
                return true;
            },
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = current = max = 0;
                return false;
            },
            SetDdcBrightness: (_, _) => false);

        var service = new BrightnessService(backend);
        var display = CreateInternalDisplay();

        Task dimTask = service.DimDisplayAsync(display, 15);
        Assert(enteredGet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting for WMI probe entry");

        Task restoreTask = service.RestoreDisplayAsync(display);
        releaseGet.Set();

        Assert(Task.WhenAll(dimTask, restoreTask).Wait(TimeSpan.FromSeconds(5)), "Tasks did not finish in time");
        Assert(setCalls.Count == 0, $"Stale dim must abort without writing hardware, got [{string.Join(", ", setCalls)}]");
        Assert(display.CurrentHardwareBrightness == 80, "CurrentHardwareBrightness must stay 80");
    }

    private static void TestBrightnessDimRestoreAllRace()
    {
        // Case 1: RestoreAllAsync while DimDisplayAsync is still probing.
        using var enteredGet = new ManualResetEventSlim(false);
        using var releaseGet = new ManualResetEventSlim(false);
        var probeSetCalls = new List<int>();
        var probeService = new BrightnessService(new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () =>
            {
                enteredGet.Set();
                Assert(releaseGet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release probe");
                return 80;
            },
            SetWmiBrightness: level =>
            {
                lock (probeSetCalls) probeSetCalls.Add(level);
                return true;
            },
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = current = max = 0;
                return false;
            },
            SetDdcBrightness: (_, _) => false));

        var d1 = CreateInternalDisplay("INT-RACE-1");
        Task dimProbeTask = probeService.DimDisplayAsync(d1, 15);
        Assert(enteredGet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting for WMI probe");

        Task restoreAllAsyncTask = probeService.RestoreAllAsync();
        releaseGet.Set();
        Assert(Task.WhenAll(dimProbeTask, restoreAllAsyncTask).Wait(TimeSpan.FromSeconds(5)), "RestoreAllAsync race timed out");
        Assert(probeSetCalls.Count == 0, $"RestoreAllAsync must abort in-flight dim probe, got [{string.Join(", ", probeSetCalls)}]");

        // Case 2: Synchronous RestoreAll while SetWmiBrightness(15) is already executing.
        using var enteredSet = new ManualResetEventSlim(false);
        using var releaseSet = new ManualResetEventSlim(false);
        var setCalls = new List<int>();
        int firstSet = 1;
        var setService = new BrightnessService(new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () => 80,
            SetWmiBrightness: level =>
            {
                if (Interlocked.Exchange(ref firstSet, 0) == 1)
                {
                    enteredSet.Set();
                    Assert(releaseSet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release SetWmiBrightness");
                }
                lock (setCalls) setCalls.Add(level);
                return true;
            },
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = current = max = 0;
                return false;
            },
            SetDdcBrightness: (_, _) => false));

        var d2 = CreateInternalDisplay("INT-RACE-2");
        Task dimSetTask = setService.DimDisplayAsync(d2, 15);
        Assert(enteredSet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting for SetWmiBrightness entry");

        Task restoreAllTask = Task.Run(setService.RestoreAll);
        Thread.Sleep(50);
        releaseSet.Set();

        Assert(Task.WhenAll(dimSetTask, restoreAllTask).Wait(TimeSpan.FromSeconds(5)), "RestoreAll race timed out");
        Assert(setCalls.SequenceEqual([15, 80]), $"RestoreAll must restore after in-flight set completes, got [{string.Join(", ", setCalls)}]");
        Assert(d2.CurrentHardwareBrightness == 80, $"Expected restored brightness 80, got {d2.CurrentHardwareBrightness}");
    }

    private static void TestBrightnessDimBlackoutRace()
    {
        using var enteredGet = new ManualResetEventSlim(false);
        using var releaseGet = new ManualResetEventSlim(false);
        int callIndex = 0;
        var setCalls = new List<int>();
        var service = new BrightnessService(new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () =>
            {
                if (Interlocked.Increment(ref callIndex) == 1)
                {
                    enteredGet.Set();
                    Assert(releaseGet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release first probe");
                }
                return 80;
            },
            SetWmiBrightness: level =>
            {
                lock (setCalls) setCalls.Add(level);
                return true;
            },
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = current = max = 0;
                return false;
            },
            SetDdcBrightness: (_, _) => false));

        var display = CreateInternalDisplay();
        Task dim15 = service.DimDisplayAsync(display, 15);
        Assert(enteredGet.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting for dim(15) probe");

        Task dim0 = service.DimDisplayAsync(display, 0);
        releaseGet.Set();
        Assert(Task.WhenAll(dim15, dim0).Wait(TimeSpan.FromSeconds(5)), "Dim/Blackout race timed out");

        Assert(setCalls.SequenceEqual([0]), $"Stale dim(15) must not run after blackout dim(0), got [{string.Join(", ", setCalls)}]");
        Assert(display.CurrentHardwareBrightness == 0, "Brightness must remain 0 after blackout race");

        service.RestoreDisplayAsync(display).GetAwaiter().GetResult();
        Assert(setCalls.SequenceEqual([0, 80]), $"Restore must return to 80, got [{string.Join(", ", setCalls)}]");
    }

    private static void TestBrightnessFailedDimDoesNotSaveOriginal()
    {
        var setCalls = new List<int>();
        var service = new BrightnessService(new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () => 80,
            SetWmiBrightness: level =>
            {
                lock (setCalls) setCalls.Add(level);
                return false;
            },
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = current = max = 0;
                return false;
            },
            SetDdcBrightness: (_, _) => false));

        var display = CreateInternalDisplay();
        service.DimDisplayAsync(display, 15).GetAwaiter().GetResult();
        Assert(setCalls.SequenceEqual([15]), "Expected single failed dim attempt");
        Assert(display.CurrentHardwareBrightness == 80, "Failed dim must not change CurrentHardwareBrightness");

        service.RestoreDisplayAsync(display).GetAwaiter().GetResult();
        Assert(setCalls.SequenceEqual([15]), "Restore must not run when initial dim failed");
    }

    private static void TestJsonFileStoreTrySaveAtomic()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"OledCareTrySaveTest_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempDir);
            string path = Path.Combine(tempDir, "settings.json");
            var settings = AppSettings.CreateDefault();
            Assert(JsonFileStore.TrySaveAtomic(path, settings, out string? okErr, maxAttempts: 2) && okErr is null, "TrySaveAtomic should succeed on writable path");

            // Lock target file exclusively so atomic replace fails cleanly with IOException caught.
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                bool saved = JsonFileStore.TrySaveAtomic(path, settings, out string? err, maxAttempts: 2);
                Assert(!saved, "TrySaveAtomic must return false when target file is locked");
                Assert(!string.IsNullOrWhiteSpace(err), "TrySaveAtomic failure must include an error message");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void TestFullscreenCandidateClassification()
    {
        var mon = new RectInt(0, 0, 1920, 1080);
        const long wsCaption = 0x00C00000L;
        const long wsThickFrame = 0x00040000L;
        const long wsPopup = 0x80000000L;
        const long wsExTopmost = 0x00000008L;
        const long wsExTransparent = 0x00000020L;
        const long wsExNoActivate = 0x08000000L;

        Assert(!SystemActivityService.IsFullscreenWindowCandidate(mon, mon, wsPopup, isZoomed: true, "Chrome_WidgetWin_1"), "Maximized custom-chrome window with auto-hide taskbar must not trigger fullscreen");
        Assert(SystemActivityService.IsFullscreenWindowCandidate(mon, mon, wsPopup, isZoomed: false, "GameWindowClass"), "Borderless fullscreen window must trigger fullscreen");
        Assert(!SystemActivityService.IsFullscreenWindowCandidate(mon, mon, wsCaption | wsThickFrame, isZoomed: true, "ApplicationFrameWindow"), "Maximized UWP frame must not trigger fullscreen");
        Assert(SystemActivityService.IsFullscreenWindowCandidate(mon, mon, wsCaption, isZoomed: false, "ApplicationFrameWindow"), "Fullscreen UWP frame without thickframe must trigger fullscreen");
        Assert(!SystemActivityService.IsFullscreenWindowCandidate(new RectInt(10, 10, 1910, 1070), mon, wsPopup, isZoomed: false, "Popup"), "Window not covering bounds must not trigger fullscreen");

        Assert(SystemActivityService.IsOccludingNormalWindow(new RectInt(100, 100, 900, 700), exStyle: 0), "Standard app window must occlude lower Z-order");
        Assert(!SystemActivityService.IsOccludingNormalWindow(new RectInt(100, 100, 900, 700), wsExTopmost), "Topmost window must not count as normal occluder");
        Assert(!SystemActivityService.IsOccludingNormalWindow(new RectInt(100, 100, 900, 700), wsExTransparent), "Click-through overlay must not occlude");
        Assert(!SystemActivityService.IsOccludingNormalWindow(new RectInt(100, 100, 900, 700), wsExNoActivate), "No-activate overlay must not occlude");
        Assert(!SystemActivityService.IsOccludingNormalWindow(new RectInt(0, 0, 100, 100), exStyle: 0), "Tiny window must not occlude");
    }

    private static void TestPixelShiftDriftAndDedupe()
    {
        var initial = new RectInt(200, 200, 1000, 700);
        RectInt current = initial;
        int appliedDx = 0;
        int appliedDy = 0;
        var workArea = new RectInt(0, 0, 1920, 1080);

        for (int step = 1; step <= PixelShiftCalculator.OrbitStepCount; step++)
        {
            RectInt baseRect = PixelShiftCalculator.ComputeRestoreRect(current, appliedDx, appliedDy);
            var shift = PixelShiftCalculator.ComputeNextShift(current, appliedDx, appliedDy, step % PixelShiftCalculator.OrbitStepCount, 2, workArea);
            Assert(shift.ShouldMove, $"Step {step} should compute move");

            // Simulate window clamping X movement by 1px (e.g., DPI rounding / WM_WINDOWPOSCHANGING).
            int clampedDx = Math.Sign(shift.TargetRect.Left - current.Left) * Math.Max(0, Math.Abs(shift.TargetRect.Left - current.Left) - 1);
            int clampedDy = shift.TargetRect.Top - current.Top;
            RectInt actual = current.Offset(clampedDx, clampedDy);

            (appliedDx, appliedDy) = PixelShiftService.ComputeActualAppliedDelta(baseRect, actual);
            current = actual;
        }

        RectInt restored = PixelShiftCalculator.ComputeRestoreRect(current, appliedDx, appliedDy);
        Assert(restored == initial, $"Restore after clamped shifts must return exact initial rect {initial}, got {restored}");
    }

    private static void TestInputActivityTrackerJitterAndWake()
    {
        var tracker = new InputActivityTracker();

        var init = tracker.Evaluate(500, 500, true, 1000, false, false, 6);
        Assert(!init.AnyActivity && !init.CursorOrClickActivity, "Initial sample must not report activity");

        var jitter = tracker.Evaluate(501, 500, true, 1050, false, false, 6);
        Assert(!jitter.AnyActivity, "1px cursor jitter inside deadzone must be ignored");

        var jitterWithKey = tracker.Evaluate(502, 500, true, 1100, false, keyboardActivity: true, 6);
        Assert(jitterWithKey.AnyActivity && !jitterWithKey.CursorOrClickActivity, "Concurrent 1px jitter + keyboard tap must wake without forcing cursor monitor");

        var jitterWithClick = tracker.Evaluate(503, 500, true, 1150, mouseButtonActivity: true, keyboardActivity: false, 6);
        Assert(jitterWithClick.AnyActivity && jitterWithClick.CursorOrClickActivity, "Concurrent 1px jitter + fast click must wake cursor monitor");

        var scrollOnly = tracker.Evaluate(503, 500, true, 1200, false, false, 6);
        Assert(scrollOnly.AnyActivity && !scrollOnly.CursorOrClickActivity, "Tick advance without cursor movement (scroll wheel) must wake");

        var realMove = tracker.Evaluate(520, 500, true, 1250, false, false, 6);
        Assert(realMove.AnyActivity && realMove.CursorOrClickActivity, "Cursor move past deadzone must wake cursor monitor");
    }

    private static void TestStaticUiGuardRgbParsing()
    {
        Assert(StaticUiGuardService.TryParseRgbColorRef("0 120 215", out uint c1) && c1 == 0x00D77800u, "Standard RGB -> Win32 COLORREF BGR");
        Assert(StaticUiGuardService.TryParseRgbColorRef("  255   0  128 ", out uint c2) && c2 == 0x008000FFu, "Whitespace-padded RGB must parse");
        Assert(!StaticUiGuardService.TryParseRgbColorRef("", out _), "Empty string must fail");
        Assert(!StaticUiGuardService.TryParseRgbColorRef("999 0 0", out _), "Out-of-range byte must fail");
        Assert(!StaticUiGuardService.TryParseRgbColorRef("abc def ghi", out _), "Non-numeric RGB must fail");
        Assert(!StaticUiGuardService.TryParseRgbColorRef("10 20", out _), "Missing channel must fail");
    }

    private static void TestDisplayDiscoveryClonedTargetSelection()
    {
        var extProjector = new DisplayDiscoveryService.CcdTargetMetadata("EPSON PJ", @"\\?\DISPLAY#SEC1234", 0x4C2D, 0x1234, 5, 0, 60);
        var oledPanel = new DisplayDiscoveryService.CcdTargetMetadata("ATNA56YX03", @"\\?\DISPLAY#SDC4161", 0x834C, 0x4161, 11, 0, 120);
        var chosenOled = DisplayDiscoveryService.SelectPrimaryTarget([extProjector, oledPanel]);
        Assert(chosenOled.FriendlyName == "ATNA56YX03", "Cloned OLED target must win over external projector");

        var extMonitor = new DisplayDiscoveryService.CcdTargetMetadata("DELL U2723QE", @"\\?\DISPLAY#DEL42A0", 0xAC10, 0x42A0, 10, 0, 60);
        var internalLcd = new DisplayDiscoveryService.CcdTargetMetadata("B156HAN02", @"\\?\DISPLAY#AUO21ED", 0xAF06, 0x21ED, 11, 0, 60);
        var chosenInternal = DisplayDiscoveryService.SelectPrimaryTarget([extMonitor, internalLcd]);
        Assert(chosenInternal.FriendlyName == "B156HAN02", "Internal panel must win over external when neither is OLED");
    }

    private static void TestBrightnessServiceRefreshUndimmed()
    {
        int wmiValue = 75;
        uint ddcCurrent = 60;
        var service = new BrightnessService(new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () => wmiValue,
            SetWmiBrightness: _ => true,
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = 0;
                current = ddcCurrent;
                max = 100;
                return true;
            },
            SetDdcBrightness: (_, _) => true));

        var internalDisp = CreateInternalDisplay("INT-R");
        var externalDisp = CreateExternalDisplay("EXT-R");
        service.DimDisplayAsync(internalDisp, 15).GetAwaiter().GetResult();
        Assert(internalDisp.CurrentHardwareBrightness == 15, "Internal display should be dimmed to 15");

        wmiValue = 90;
        ddcCurrent = 42;
        service.RefreshUndimmedBrightnessAsync([internalDisp, externalDisp]).GetAwaiter().GetResult();

        Assert(internalDisp.CurrentHardwareBrightness == 15, "Dimmed display brightness must not be overwritten by background refresh");
        Assert(externalDisp.CurrentHardwareBrightness == 42, "Undimmed external display must reflect updated brightness");
    }

    private static void TestOrchestratorPausePrecedence()
    {
        var display = CreateInternalDisplay();
        var fg = new ForegroundWindowInfo(1, display.MonitorHandle, 123, "obs64", "Qt", false, default);
        var audio = new List<ActiveAudioSession> { new(456, "vlc", 0.5f, [display.MonitorHandle]) };
        int probeCount = 0;
        (bool, string) Probe()
        {
            probeCount++;
            return (true, "game");
        }

        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(true, true, false, true, false, true, display, fg, ["obs64"], true, Probe, true, audio, true).Reason == PauseReason.MaintenanceActive, "MaintenanceActive must have highest precedence");
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, true, false, true, false, true, display, fg, ["obs64"], true, Probe, true, audio, true).Reason == PauseReason.SessionLocked, "SessionLocked precedence");
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, false, false, true, false, true, display, fg, ["obs64"], true, Probe, true, audio, true).Reason == PauseReason.GlobalDisabled, "GlobalDisabled precedence");
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, false, true, true, false, true, display, fg, ["obs64"], true, Probe, true, audio, true).Reason == PauseReason.ManualPause, "ManualPause precedence");
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, false, true, false, false, true, display, fg, ["obs64"], true, Probe, true, audio, true).Reason == PauseReason.GameMode, "GameMode precedence");
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, false, true, false, false, false, display, fg, ["obs64"], true, Probe, true, audio, true).Reason == PauseReason.WhitelistedProcess, "WhitelistedProcess precedence");
        Assert(probeCount == 0, "Fullscreen probe must be short-circuited by higher-precedence pause reasons");

        var fgOther = new ForegroundWindowInfo(1, display.MonitorHandle, 123, "notepad", "Notepad", false, default);
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, false, true, false, false, false, display, fgOther, ["obs64"], true, Probe, true, audio, true).Reason == PauseReason.FullscreenApp, "FullscreenApp precedence over MediaOrCall");
        Assert(probeCount == 1, "Fullscreen probe should execute when no higher pause applies");
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, false, true, false, false, false, display, fgOther, ["obs64"], false, Probe, true, audio, false).Reason == PauseReason.MediaOrCall, "MediaOrCall via audio session");
        Assert(ProtectionOrchestrator.EvaluatePauseReasonCore(false, false, true, false, false, false, display, fgOther, ["obs64"], false, Probe, false, audio, false).Reason == PauseReason.None, "None when no pause applies");
    }

    private static void TestOrchestratorHardwareDimSequencing()
    {
        var setCalls = new List<int>();
        var service = new BrightnessService(new BrightnessService.BrightnessBackend(
            GetWmiBrightness: () => 80,
            SetWmiBrightness: level =>
            {
                lock (setCalls) setCalls.Add(level);
                return true;
            },
            GetDdcBrightness: (nint _, out uint min, out uint current, out uint max) =>
            {
                min = current = max = 0;
                return false;
            },
            SetDdcBrightness: (_, _) => false));

        var controller = new HardwareDimController(service);
        var display = CreateInternalDisplay("INT-SEQ");
        var profile = new PowerProfileSettings { HardwareBacklightDimEnabled = true, HardwareBacklightDimPercent = 15 };

        Assert(controller.Update(display, profile, IdleStage.Active, suppressDim: false) is null, "Active without prior dim must not issue task");
        (controller.Update(display, profile, IdleStage.Dimmed, suppressDim: false) ?? Task.CompletedTask).GetAwaiter().GetResult();
        Assert(controller.Update(display, profile, IdleStage.Dimmed, suppressDim: false) is null, "Duplicate Dimmed tick must not re-dim");
        profile.HardwareBacklightDimPercent = 25;
        (controller.Update(display, profile, IdleStage.Dimmed, suppressDim: false) ?? Task.CompletedTask).GetAwaiter().GetResult();
        (controller.Update(display, profile, IdleStage.Blackout, suppressDim: false) ?? Task.CompletedTask).GetAwaiter().GetResult();
        (controller.Update(display, profile, IdleStage.Blackout, suppressDim: true) ?? Task.CompletedTask).GetAwaiter().GetResult(); // session lock restores
        controller.RestoreAll();

        Assert(setCalls.SequenceEqual([15, 25, 0, 80]), $"Unexpected hardware dim sequence: [{string.Join(", ", setCalls)}]");
        Assert(display.CurrentHardwareBrightness == 80, "Expected final brightness 80 after lock restore");
    }

    private static void TestOrchestratorRestCycleAndDisplayOff()
    {
        var settings = AppSettings.CreateDefault();
        settings.RestReminderEnabled = true;
        settings.RestReminderHours = 1.0;
        settings.RestAutoResetMinutes = 10;

        var record = new DisplayUsageRecord { HardwareId = "TEST-REST", DisplayName = "OLED" };
        var state = new DisplayRuntimeState { HardwareId = "TEST-REST" };
        DateTime nowUtc = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        DateTime nowLocal = new(2026, 12, 20, 18, 0, 0, DateTimeKind.Local);

        bool notify = ProtectionOrchestrator.ApplyUsageAndRestStep(record, state, isResting: false, deltaSeconds: 3600, nominalBrightness: 100, settings, nowUtc, nowLocal, out bool reset);
        Assert(notify && !reset && state.RestReminderDue, "60 active min at 100% must trigger 1h rest reminder");
        AssertApprox(record.CurrentCycleActiveMinutes, 60.0, 1e-6, "Active cycle minutes accumulated");

        // Display off (isResting = true) must stop accumulating wear and count continuous rest.
        bool notifyWhileOff = ProtectionOrchestrator.ApplyUsageAndRestStep(record, state, isResting: true, deltaSeconds: 300, nominalBrightness: 100, settings, nowUtc.AddMinutes(5), nowLocal.AddMinutes(5), out bool resetMid);
        Assert(!notifyWhileOff && !resetMid, "5 min rest must not reset 10m cycle");
        AssertApprox(record.CurrentCycleActiveMinutes, 60.0, 1e-6, "Wear must not accumulate while resting/display off");

        ProtectionOrchestrator.ApplyUsageAndRestStep(record, state, isResting: true, deltaSeconds: 300, nominalBrightness: 100, settings, nowUtc.AddMinutes(10), nowLocal.AddMinutes(10), out bool resetDone);
        Assert(resetDone && !state.RestReminderDue && record.CurrentCycleActiveMinutes == 0, "10 min rest must auto-reset cycle");

        Assert(!ProtectionOrchestrator.ShouldResetCycleAfterSleep(9.9, 10), "9.9m sleep must not reset 10m cycle");
        Assert(ProtectionOrchestrator.ShouldResetCycleAfterSleep(10.0, 10), "10.0m sleep must reset 10m cycle");
        Assert(!ProtectionOrchestrator.IsDisplayEligibleForPixelShift(IdleStage.Dimmed, PauseReason.None, 30, 10), "Dimmed display must not pixel-shift");
        Assert(!ProtectionOrchestrator.IsDisplayEligibleForPixelShift(IdleStage.Active, PauseReason.FullscreenApp, 30, 10), "Paused display must not pixel-shift");
        Assert(!ProtectionOrchestrator.IsDisplayEligibleForPixelShift(IdleStage.Active, PauseReason.None, 5, 10), "Recently active display must not pixel-shift");
        Assert(ProtectionOrchestrator.IsDisplayEligibleForPixelShift(IdleStage.Active, PauseReason.None, 10, 10), "Idle Active unpaused display must pixel-shift");
    }

    private static void TestColorThemesAndPalettes()
    {
        var enumValues = Enum.GetValues<AppColorTheme>();
        var themes = ThemeManager.AllThemes;
        Assert(themes.Count == enumValues.Length, $"Expected {enumValues.Length} themes, got {themes.Count}");

        var seenIds = new HashSet<AppColorTheme>();
        foreach (var palette in themes)
        {
            Assert(seenIds.Add(palette.Id), $"Duplicate theme id: {palette.Id}");
            Assert(!string.IsNullOrWhiteSpace(palette.DisplayName), $"{palette.Id} DisplayName must not be empty");
            Assert(!string.IsNullOrWhiteSpace(palette.Tagline), $"{palette.Id} Tagline must not be empty");

            if (palette.IsTrueBlack)
            {
                Assert(palette.Bg == Colors.Black, $"{palette.Id} true-black theme must have #000000 Bg");
            }
            else if (palette.IsDark)
            {
                Assert(palette.Bg != Colors.Black, $"{palette.Id} soft-dark theme should not use pure #000000 Bg");
            }

            Assert(palette.IsDark == (RelativeLuminance(palette.Bg) < 0.5), $"{palette.Id} IsDark flag mismatch with Bg luminance");

            double textOnBg = ContrastRatio(palette.TextPrimary, palette.Bg);
            double textOnCard = ContrastRatio(palette.TextPrimary, palette.Card);
            double accentFgOnBtn = ContrastRatio(palette.AccentForeground, palette.AccentButtonBg);
            Assert(textOnBg >= 4.5, $"{palette.Id} TextPrimary on Bg contrast {textOnBg:0.00} < 4.5");
            Assert(textOnCard >= 4.5, $"{palette.Id} TextPrimary on Card contrast {textOnCard:0.00} < 4.5");
            Assert(accentFgOnBtn >= 4.5, $"{palette.Id} AccentForeground on AccentButtonBg contrast {accentFgOnBtn:0.00} < 4.5");

            double accentWarningDist = RgbDistance(palette.Accent, palette.Warning);
            Assert(accentWarningDist > 40.0, $"{palette.Id} Accent vs Warning RGB distance {accentWarningDist:0.0} must exceed 40");

            var dict = ThemeManager.BuildResourceDictionary(palette);
            foreach (string colorKey in ThemeManager.RequiredColorKeys)
            {
                Assert(dict.Contains(colorKey) && dict[colorKey] is Color, $"{palette.Id} missing Color key {colorKey}");
            }

            foreach (string brushKey in ThemeManager.RequiredBrushKeys)
            {
                Assert(dict.Contains(brushKey) && dict[brushKey] is SolidColorBrush scb && scb.IsFrozen,
                    $"{palette.Id} missing or unfrozen SolidColorBrush key {brushKey}");
            }
        }

        // Unknown enum fallback
        Assert(ThemeManager.GetPalette((AppColorTheme)999).Id == AppColorTheme.OledEmerald, "Unknown theme must fall back to OledEmerald");

        // In-place resource dictionary swapping without leaking merged dictionaries
        var hostResources = new ResourceDictionary();
        hostResources.MergedDictionaries.Add(new ResourceDictionary { ["UnrelatedKey"] = "keep" });

        ThemeManager.ApplyThemeToResources(hostResources, AppColorTheme.OledSapphire);
        Assert(hostResources.MergedDictionaries.Count == 2, "First theme apply should insert exactly one palette dictionary");
        Assert(hostResources["OledAccentBrush"] is SolidColorBrush sap && sap.Color == ThemeManager.GetPalette(AppColorTheme.OledSapphire).Accent,
            "Sapphire accent brush must be active");
        Assert((Color)hostResources["OledBgColor"] == Colors.Black, "Sapphire Bg must be #000000");

        ThemeManager.ApplyThemeToResources(hostResources, AppColorTheme.SoftDaylight);
        Assert(hostResources.MergedDictionaries.Count == 2, "Second theme apply must replace palette dictionary in-place");
        Assert(hostResources["OledAccentBrush"] is SolidColorBrush day && day.Color == ThemeManager.GetPalette(AppColorTheme.SoftDaylight).Accent,
            "SoftDaylight accent brush must be active");
        Assert((Color)hostResources["OledBgColor"] == ThemeManager.GetPalette(AppColorTheme.SoftDaylight).Bg,
            "SoftDaylight Bg must update");
        Assert(Equals(hostResources["UnrelatedKey"], "keep"), "Unrelated merged dictionary must remain untouched");
    }

    private static void TestProtectionActiveStateMatrix()
    {
        Assert(ProtectionOrchestrator.ComputeIsProtectionActive(true, false, false, 1), "Enabled, unpaused, non-game, 1 OLED -> active");
        Assert(ProtectionOrchestrator.ComputeIsProtectionActive(true, false, false, 2), "Enabled, unpaused, non-game, 2 OLED -> active");
        Assert(!ProtectionOrchestrator.ComputeIsProtectionActive(false, false, false, 1), "Disabled -> idle");
        Assert(!ProtectionOrchestrator.ComputeIsProtectionActive(true, true, false, 1), "Manually paused -> idle");
        Assert(!ProtectionOrchestrator.ComputeIsProtectionActive(true, false, true, 1), "Game Mode -> idle");
        Assert(!ProtectionOrchestrator.ComputeIsProtectionActive(true, false, false, 0), "0 OLED displays -> idle");
    }

    private static void TestOledCareIconRenderer()
    {
        var (outerRing, crescent) = OledCareIconRenderer.GetGeometries();
        Assert(!outerRing.Bounds.IsEmpty, "Outer ring geometry must not be empty");
        Assert(!crescent.Bounds.IsEmpty, "Crescent geometry must not be empty");

        static Color BrushColor(Brush b) => ((SolidColorBrush)b).Color;
        var (darkRing, darkActive) = OledCareIconRenderer.GetBrushes(OledCareIconSurface.DarkTaskbar, true);
        var (_, darkIdle) = OledCareIconRenderer.GetBrushes(OledCareIconSurface.DarkTaskbar, false);
        Assert(BrushColor(darkRing) == Color.FromRgb(0x94, 0xA3, 0xB8), "DarkTaskbar ring must be #94A3B8");
        Assert(BrushColor(darkActive) == Color.FromRgb(0x10, 0xB9, 0x81), "DarkTaskbar active crescent must be #10B981");
        Assert(BrushColor(darkIdle) == Color.FromRgb(0x94, 0xA3, 0xB8), "DarkTaskbar idle crescent must be #94A3B8");

        var (oledRing, oledIdle) = OledCareIconRenderer.GetBrushes(OledCareIconSurface.OledBlack, false);
        var (_, oledActive) = OledCareIconRenderer.GetBrushes(OledCareIconSurface.OledBlack, true);
        Assert(BrushColor(oledRing) == Color.FromRgb(0x33, 0x3D, 0x4B), "OledBlack ring must be #333D4B");
        Assert(BrushColor(oledIdle) == Color.FromRgb(0x33, 0x3D, 0x4B), "OledBlack idle crescent must be #333D4B");
        Assert(BrushColor(oledActive) == Color.FromRgb(0x10, 0xB9, 0x81), "OledBlack active crescent must be #10B981");

        var (lightRing, lightActive) = OledCareIconRenderer.GetBrushes(OledCareIconSurface.LightMode, true);
        var (_, lightIdle) = OledCareIconRenderer.GetBrushes(OledCareIconSurface.LightMode, false);
        Assert(BrushColor(lightRing) == Color.FromRgb(0x2B, 0x33, 0x3E), "LightMode ring must be #2B333E");
        Assert(BrushColor(lightIdle) == Color.FromRgb(0x64, 0x74, 0x8B), "LightMode idle crescent must be #64748B");
        Assert(BrushColor(lightActive) == Color.FromRgb(0x05, 0x96, 0x69), "LightMode active crescent must be #059669");

        byte[] act16Png = OledCareIconRenderer.RenderPngFrame(OledCareIconSurface.DarkTaskbar, true, 16, 96.0);
        byte[] idl16Png = OledCareIconRenderer.RenderPngFrame(OledCareIconSurface.DarkTaskbar, false, 16, 96.0);
        byte[] act32HiDpi = OledCareIconRenderer.RenderPngFrame(OledCareIconSurface.DarkTaskbar, true, 32, 192.0);
        byte[] act32StdDpi = OledCareIconRenderer.RenderPngFrame(OledCareIconSurface.DarkTaskbar, true, 32, 96.0);

        static (int W, int H, byte[] Bgra) DecodePng(byte[] png)
        {
            using var ms = new MemoryStream(png);
            var dec = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var bmp = dec.Frames[0];
            var bgra = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(bgra, bmp.PixelWidth * 4, 0);
            return (bmp.PixelWidth, bmp.PixelHeight, bgra);
        }

        var dAct16 = DecodePng(act16Png);
        var dIdl16 = DecodePng(idl16Png);
        var dAct32Hi = DecodePng(act32HiDpi);
        var dAct32Std = DecodePng(act32StdDpi);
        Assert(dAct16.W == 16 && dAct16.H == 16, "16px @ 96 DPI must be 16x16");
        Assert(dAct32Hi.W == 32 && dAct32Hi.H == 32, "32px @ 192 DPI must be 32x32");
        Assert(dAct32Hi.Bgra.SequenceEqual(dAct32Std.Bgra), "16 DIP @ 192 DPI and 32 DIP @ 96 DPI must rasterize identically");

        static bool HasStrongEmerald(byte[] bgra)
        {
            for (int i = 0; i < bgra.Length; i += 4)
            {
                if (bgra[i + 3] > 180 && bgra[i + 1] > bgra[i + 2] + 40 && bgra[i + 1] > bgra[i] + 20)
                {
                    return true;
                }
            }
            return false;
        }

        Assert(HasStrongEmerald(dAct16.Bgra), "Active 16px dark-taskbar icon must show emerald crescent");
        Assert(!HasStrongEmerald(dIdl16.Bgra), "Idle 16px dark-taskbar icon must stay monochrome slate");

        byte[] icoBytes = OledCareIconRenderer.BuildIcoBytes(OledCareIconSurface.DarkTaskbar, true, OledCareIconRenderer.AppIconSizes);
        Assert(icoBytes.Length > 1000, "Multi-size ICO must be non-trivial");
        Assert(BitConverter.ToUInt16(icoBytes, 0) == 0 && BitConverter.ToUInt16(icoBytes, 2) == 1, "ICO header must be valid");
        Assert(BitConverter.ToUInt16(icoBytes, 4) == OledCareIconRenderer.AppIconSizes.Length, "ICO frame count must match AppIconSizes");

        using (var trayActive = OledCareIconRenderer.CreateTrayIcon(OledCareIconSurface.DarkTaskbar, true, 16))
        using (var trayIdle = OledCareIconRenderer.CreateTrayIcon(OledCareIconSurface.LightMode, false, 32))
        {
            Assert(trayActive.Width == 16 && trayActive.Height == 16, "Tray active icon must resolve 16x16");
            Assert(trayIdle.Width == 32 && trayIdle.Height == 32, "Tray idle icon must resolve 32x32");
            using var bmp = trayActive.ToBitmap();
            Assert(bmp.Width == 16 && bmp.Height == 16, "Tray icon bitmap conversion must succeed");
        }

        var assembly = typeof(OledCareIconRenderer).Assembly;
        string gResName = $"{assembly.GetName().Name}.g.resources";
        using var gResStream = assembly.GetManifestResourceStream(gResName);
        Assert(gResStream is not null, "Compiled assembly must contain WPF g.resources");
        using var reader = new System.Resources.ResourceReader(gResStream!);
        bool foundEmbeddedIco = false;
        foreach (System.Collections.DictionaryEntry entry in reader)
        {
            if (string.Equals(entry.Key as string, "assets/oledcare.ico", StringComparison.OrdinalIgnoreCase))
            {
                foundEmbeddedIco = true;
                break;
            }
        }
        Assert(foundEmbeddedIco, "Embedded resource assets/oledcare.ico must exist in OledCare assembly");

        string? dir = AppContext.BaseDirectory;
        string? repoRoot = null;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "OledCare.sln")))
            {
                repoRoot = dir;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        Assert(repoRoot is not null, "Repo root with OledCare.sln must be discoverable");
        string icoPath = Path.Combine(repoRoot!, "src", "OledCare.App", "Assets", "oledcare.ico");
        Assert(File.Exists(icoPath), "Assets/oledcare.ico must exist on disk");
        byte[] diskIco = File.ReadAllBytes(icoPath);
        Assert(BitConverter.ToUInt16(diskIco, 4) == 8, "Assets/oledcare.ico must contain 8 size frames");
        using var diskMs = new MemoryStream(diskIco);
        var wpfDecoder = new IconBitmapDecoder(diskMs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        int[] widths = wpfDecoder.Frames.Select(f => f.PixelWidth).OrderBy(x => x).ToArray();
        Assert(widths.SequenceEqual(OledCareIconRenderer.AppIconSizes), $"Unexpected ICO frame widths: {string.Join(",", widths)}");
    }

    private static void TestOledCareIconView()
    {
        var view = new OledCareIconView();
        Assert(view.IsProtectionActive, "OledCareIconView must default to active");
        Assert(view.Surface == OledCareIconSurface.DarkTaskbar, "OledCareIconView must default to DarkTaskbar");

        foreach (AppThemePalette palette in ThemeManager.AllThemes)
        {
            view.ApplyThemePalette(palette);
            OledCareIconSurface expectedSurface = !palette.IsDark
                ? OledCareIconSurface.LightMode
                : palette.IsTrueBlack
                    ? OledCareIconSurface.OledBlack
                    : OledCareIconSurface.DarkTaskbar;
            Assert(view.Surface == expectedSurface, $"Palette {palette.Id} must select {expectedSurface}");
            var active = (SolidColorBrush)view.Resources["OledCareActiveCrescentBrush"];
            Assert(active.Color == palette.Accent, $"Palette {palette.Id} must apply theme accent to active crescent");
        }

        view.IsProtectionActive = false;
        Assert(!view.IsProtectionActive, "IsProtectionActive setter must update DP");

        view.Measure(new Size(32, 32));
        view.Arrange(new Rect(0, 0, 32, 32));
        view.UpdateLayout();
        var idleLayer = (System.Windows.Controls.Canvas)view.FindName("IdleLayer");
        var activeLayer = (System.Windows.Controls.Canvas)view.FindName("ActiveLayer");
        Assert(idleLayer.Visibility == Visibility.Visible && activeLayer.Visibility == Visibility.Collapsed,
            "Idle state must show IdleLayer and collapse ActiveLayer");

        view.IsProtectionActive = true;
        view.UpdateLayout();
        Assert(idleLayer.Visibility == Visibility.Collapsed && activeLayer.Visibility == Visibility.Visible,
            "Active state must collapse IdleLayer and show ActiveLayer");
    }

    private static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static double ContrastRatio(Color a, Color b)
    {
        double l1 = RelativeLuminance(a);
        double l2 = RelativeLuminance(b);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RgbDistance(Color a, Color b)
    {
        double dr = a.R - b.R;
        double dg = a.G - b.G;
        double db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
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

    private sealed class InMemoryStartupRegistryStore : IStartupRegistryStore
    {
        public string? RunValue { get; set; }
        public byte[]? ApprovedValue { get; set; }
        public bool ThrowOnWrite { get; set; }

        public string? ReadRunValue() => RunValue;

        public void WriteRunValue(string command)
        {
            if (ThrowOnWrite)
            {
                throw new UnauthorizedAccessException("Simulated registry write failure.");
            }
            RunValue = command;
        }

        public void DeleteRunValue()
        {
            if (ThrowOnWrite)
            {
                throw new UnauthorizedAccessException("Simulated registry delete failure.");
            }
            RunValue = null;
        }

        public byte[]? ReadStartupApprovedValue() => ApprovedValue is null ? null : (byte[])ApprovedValue.Clone();

        public void WriteStartupApprovedEnabled()
        {
            if (ThrowOnWrite)
            {
                throw new UnauthorizedAccessException("Simulated registry write failure.");
            }
            ApprovedValue = [0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        }

        public void DeleteStartupApprovedValue()
        {
            if (ThrowOnWrite)
            {
                throw new UnauthorizedAccessException("Simulated registry delete failure.");
            }
            ApprovedValue = null;
        }
    }

    private static void TestStartupCommandLogic()
    {
        string cmdMin = StartupCommandLogic.BuildRunCommand(@"C:\Program Files\OledCare\OledCare.exe", startMinimized: true, delaySeconds: 15);
        Assert(cmdMin == "\"C:\\Program Files\\OledCare\\OledCare.exe\" --autostart --minimized --delay 15",
            $"Unexpected minimized delayed command: {cmdMin}");

        string cmdDash = StartupCommandLogic.BuildRunCommand(@"C:\Apps\OledCare.exe", startMinimized: false, delaySeconds: 999);
        Assert(cmdDash == "\"C:\\Apps\\OledCare.exe\" --autostart --delay 120",
            $"Expected clamped delay 120 without --minimized, got: {cmdDash}");

        string cmdNoDelay = StartupCommandLogic.BuildRunCommand(@"C:\Apps\OledCare.exe", startMinimized: true, delaySeconds: -5);
        Assert(cmdNoDelay == "\"C:\\Apps\\OledCare.exe\" --autostart --minimized",
            $"Negative delay must be omitted, got: {cmdNoDelay}");

        var parsed1 = StartupCommandLogic.ParseLaunchArguments(["--autostart", "--minimized", "--delay", "15"]);
        Assert(parsed1.IsAutoStart && parsed1.StartMinimized && parsed1.DelaySeconds == 15 && !parsed1.SmokeTestMode,
            "Failed to parse space-delimited --delay");

        var parsed2 = StartupCommandLogic.ParseLaunchArguments(["--AUTOSTART", "--delay=30"]);
        Assert(parsed2.IsAutoStart && !parsed2.StartMinimized && parsed2.DelaySeconds == 30,
            "Failed to parse case-insensitive --delay=");

        var parsedInvalid = StartupCommandLogic.ParseLaunchArguments(["--autostart", "--delay", "abc"]);
        Assert(parsedInvalid.IsAutoStart && parsedInvalid.DelaySeconds == 0,
            "Invalid delay must fall back to 0");

        var parsedClamp = StartupCommandLogic.ParseLaunchArguments(["--autostart", "--delay=500"]);
        Assert(parsedClamp.DelaySeconds == 120, "Delay must clamp to 120");

        var parsedSmoke = StartupCommandLogic.ParseLaunchArguments(["--autostart", "--minimized", "--delay", "30", "--smoke-test"]);
        Assert(parsedSmoke.SmokeTestMode && parsedSmoke.DelaySeconds == 0,
            "--smoke-test must force delay to 0");

        Assert(StartupCommandLogic.ExtractExecutablePath("\"C:\\My Folder\\OledCare.exe\" --autostart") == @"C:\My Folder\OledCare.exe",
            "Quoted path extraction failed");
        Assert(StartupCommandLogic.ExtractExecutablePath(@"C:\Program Files\OledCare\OledCare.exe --minimized") == @"C:\Program Files\OledCare\OledCare.exe",
            "Unquoted path with spaces extraction failed");
        Assert(StartupCommandLogic.ExtractExecutablePath("   ") is null,
            "Blank command must extract null");

        Assert(StartupCommandLogic.AreSameExecutablePath(@"c:\apps\OledCare.exe", @"C:\Apps\.\OledCare.exe"),
            "Equivalent paths must compare equal");
        Assert(!StartupCommandLogic.AreSameExecutablePath(@"C:\Apps\A\OledCare.exe", @"C:\Apps\B\OledCare.exe"),
            "Different paths must not compare equal");

        Assert(StartupCommandLogic.InterpretStartupApproved(null) == StartupApprovalState.Approved, "Null StartupApproved -> Approved");
        Assert(StartupCommandLogic.InterpretStartupApproved([]) == StartupApprovalState.Approved, "Empty StartupApproved -> Approved");
        Assert(StartupCommandLogic.InterpretStartupApproved([0x02, 0, 0, 0]) == StartupApprovalState.Approved, "0x02 -> Approved");
        Assert(StartupCommandLogic.InterpretStartupApproved([0x06, 0, 0, 0]) == StartupApprovalState.Approved, "0x06 -> Approved");
        Assert(StartupCommandLogic.InterpretStartupApproved([0x03, 0, 0, 0]) == StartupApprovalState.DisabledByWindows, "0x03 -> DisabledByWindows");
        Assert(StartupCommandLogic.InterpretStartupApproved([0x07, 0, 0, 0]) == StartupApprovalState.DisabledByWindows, "0x07 -> DisabledByWindows");
    }

    private static void TestStartupServiceLifecycleAndReconcile()
    {
        string currentExe = @"C:\Apps\OledCare\OledCare.exe";
        var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { currentExe };
        var store = new InMemoryStartupRegistryStore();
        var service = new StartupService(store, () => currentExe, p => existingFiles.Contains(p));

        var settings = AppSettings.CreateDefault();
        Assert(service.GetStatus(settings).State == StartupRegistrationState.Disabled, "Initial state must be Disabled");
        Assert(!service.IsEnabled(), "Initial IsEnabled must be false");

        // Enable with delay & minimized
        settings.StartMinimizedWithWindows = true;
        settings.StartupDelaySeconds = 15;
        StartupActionResult enabled = service.ApplyConfiguration(true, true, 15);
        Assert(enabled.Success && enabled.Status.State == StartupRegistrationState.Active, "Enable must result in Active");
        Assert(store.RunValue == "\"C:\\Apps\\OledCare\\OledCare.exe\" --autostart --minimized --delay 15", "Run value mismatch");

        // Update options to Dashboard, 0s delay
        StartupActionResult updated = service.ApplyConfiguration(true, false, 0, clearWindowsDisabledBlock: false);
        Assert(updated.Success && updated.Status.State == StartupRegistrationState.Active, "Updated state must be Active");
        Assert(store.RunValue == "\"C:\\Apps\\OledCare\\OledCare.exe\" --autostart", "Updated Run value mismatch");

        // External Windows Task Manager disable
        settings.StartWithWindows = true;
        settings.StartMinimizedWithWindows = false;
        settings.StartupDelaySeconds = 0;
        store.ApprovedValue = [0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        StartupStatus blocked = service.GetStatus(settings);
        Assert(blocked.State == StartupRegistrationState.DisabledByWindows && !blocked.IsEffectivelyEnabled,
            "Task Manager block must report DisabledByWindows and not effectively enabled");

        // ReconcileOnLaunch must NOT silently clear DisabledByWindows
        StartupReconcileResult blockedReconcile = service.ReconcileOnLaunch(settings);
        Assert(blockedReconcile.Status.State == StartupRegistrationState.DisabledByWindows, "Reconcile must preserve Windows block");
        Assert(StartupCommandLogic.InterpretStartupApproved(store.ApprovedValue) == StartupApprovalState.DisabledByWindows,
            "Reconcile must not alter StartupApproved");
        Assert(!string.IsNullOrWhiteSpace(blockedReconcile.LogMessage), "Reconcile must log Windows block warning");

        // Explicit re-enable clears Windows block
        StartupActionResult reenabled = service.ApplyConfiguration(true, false, 0, clearWindowsDisabledBlock: true);
        Assert(reenabled.Success && reenabled.Status.State == StartupRegistrationState.Active,
            "Explicit enable must clear DisabledByWindows block");
        Assert(StartupCommandLogic.InterpretStartupApproved(store.ApprovedValue) == StartupApprovalState.Approved,
            "StartupApproved must be reset to enabled");

        // Legacy v1.1.1 entry upgrades cleanly via OptionsOutOfSync reconciliation
        store.RunValue = $"\"{currentExe}\" --minimized";
        settings.StartMinimizedWithWindows = true;
        settings.StartupDelaySeconds = 10;
        Assert(service.GetStatus(settings).State == StartupRegistrationState.OptionsOutOfSync, "Legacy entry must be OptionsOutOfSync");
        StartupReconcileResult upgraded = service.ReconcileOnLaunch(settings);
        Assert(upgraded.Status.State == StartupRegistrationState.Active, "Legacy entry must reconcile to Active");
        Assert(store.RunValue == "\"C:\\Apps\\OledCare\\OledCare.exe\" --autostart --minimized --delay 10",
            "Reconciled Run command must include --autostart and options");

        // Moved executable (old path missing) auto-repairs on launch
        string oldMissingExe = @"C:\OldFolder\OledCare.exe";
        store.RunValue = $"\"{oldMissingExe}\" --autostart --minimized";
        Assert(service.GetStatus(settings).State == StartupRegistrationState.PathMismatch, "Missing old path must be PathMismatch");
        StartupReconcileResult autoRepair = service.ReconcileOnLaunch(settings);
        Assert(autoRepair.Status.State == StartupRegistrationState.Active, "Moved exe must auto-repair to Active");
        Assert(store.RunValue == "\"C:\\Apps\\OledCare\\OledCare.exe\" --autostart --minimized --delay 10",
            "Auto-repaired Run value must point to current exe");

        // Existing alternate copy must NOT be overwritten on launch; explicit RepairPath fixes it
        string otherCopy = @"C:\Installed\OledCare.exe";
        existingFiles.Add(otherCopy);
        store.RunValue = $"\"{otherCopy}\" --autostart --minimized";
        StartupReconcileResult preserved = service.ReconcileOnLaunch(settings);
        Assert(preserved.Status.State == StartupRegistrationState.PathMismatch, "Existing alternate copy must stay PathMismatch");
        Assert(store.RunValue!.Contains(otherCopy, StringComparison.OrdinalIgnoreCase), "Must not overwrite existing alternate copy");
        StartupActionResult manualRepair = service.RepairPath(settings.StartMinimizedWithWindows, settings.StartupDelaySeconds);
        Assert(manualRepair.Success && manualRepair.Status.State == StartupRegistrationState.Active, "Manual RepairPath must succeed");

        // Registry write failure returns Success=false without throwing
        store.ThrowOnWrite = true;
        StartupActionResult failed = service.ApplyConfiguration(false, true, 0);
        Assert(!failed.Success && !string.IsNullOrWhiteSpace(failed.Message), "Write failure must return failed result");
        store.ThrowOnWrite = false;

        // Disable removes both Run and StartupApproved entries
        StartupActionResult disabled = service.ApplyConfiguration(false, true, 0);
        Assert(disabled.Success && disabled.Status.State == StartupRegistrationState.Disabled, "Disable must return Disabled");
        Assert(store.RunValue is null && store.ApprovedValue is null, "Disable must clean both Run and StartupApproved values");

        // Reconcile clears stale StartWithWindows=true if entry was removed externally
        settings.StartWithWindows = true;
        StartupReconcileResult syncedDisabled = service.ReconcileOnLaunch(settings);
        Assert(syncedDisabled.SettingsChanged && !settings.StartWithWindows, "Stale StartWithWindows must sync to false");
    }

    private static void TestStartupSettingsBackwardCompatibility()
    {
        const string legacyJson = """{"ProtectionEnabled":true,"StartWithWindows":true,"MinimizeToTrayOnClose":true}""";
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(legacyJson);
        Assert(loaded is not null, "Legacy JSON must deserialize");
        Assert(loaded!.StartWithWindows, "StartWithWindows must be preserved");
        Assert(loaded.StartMinimizedWithWindows, "StartMinimizedWithWindows must default to true");
        Assert(loaded.StartupDelaySeconds == 0, "StartupDelaySeconds must default to 0");
        Assert(loaded.ShowStartupNotification, "ShowStartupNotification must default to true");
        Assert(!loaded.StartupPromptDismissed, "StartupPromptDismissed must default to false");

        loaded.StartMinimizedWithWindows = false;
        loaded.StartupDelaySeconds = 30;
        loaded.ShowStartupNotification = false;
        loaded.StartupPromptDismissed = true;
        string roundTrippedJson = System.Text.Json.JsonSerializer.Serialize(loaded);
        var roundTripped = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(roundTrippedJson);
        Assert(roundTripped is not null &&
               !roundTripped.StartMinimizedWithWindows &&
               roundTripped.StartupDelaySeconds == 30 &&
               !roundTripped.ShowStartupNotification &&
               roundTripped.StartupPromptDismissed,
            "Startup settings must round-trip cleanly through JSON");
    }

    private static void SmokeTestStartupStatus()
    {
        var status = new StartupService().GetStatus();
        Console.WriteLine($"       Startup state={status.State} approval={status.ApprovalState} summary=\"{status.Summary}\"");
    }
}
