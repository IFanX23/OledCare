# OledCare

Lightweight, zero-dependency, vendor-agnostic **.NET 9 WPF** preventive OLED protection suite for Windows 10/11 laptops and multi-monitor setups.

## Features

- **Per-Display OLED Targeting:** Mark individual monitors as OLED so dimming, idle blackout, focus dimming, and wear tracking run independently per display (handles negative multi-monitor coordinates and mixed Per-Monitor V2 DPI).
- **Idle Blackout & OLED Screensavers:** Pure `#000000` blackout, Minimal Drifting Clock, and Minimal Breathing Dots with separate **AC vs. Battery** timeout profiles and mouse-jitter deadzone filtering.
- **Progressive Dimming & Active-Window Focus Mode:** Smooth idle dim overlay, optional internal WMI / external DDC/CI hardware backlight dimming (restored automatically on wake or exit), and a strictly non-topmost background dim layer placed behind the foreground window.
- **Static-UI Guards (Reversible):** Toggle Windows Taskbar Auto-Hide, Desktop Icons, pure `#000000` solid BMP wallpaper, and Windows Dark Mode. Original settings are snapshotted **once** to `%AppData%\OledCare\original_windows_state.json` before the first change, with 1-click **Restore Original Windows Settings**.
- **Smart Auto-Pause Engine:** Pauses per display during fullscreen apps/games, active video/call audio sessions (Core Audio peak detection + `ES_DISPLAY_REQUIRED`), or user-managed process whitelist (`Pick Running App`), plus timed manual pause & Game Mode.
- **Usage & Wear-Risk Tracker + Rest-Cycle Reminders:** Tracks cumulative active minutes and empirical brightness-weighted wear (`pow(clamp(b, 10, 100) / 100, 1.5)`), 7-day bar chart, configurable rest reminder (default 4.0h), "Rest Display Now" (`SC_MONITORPOWER` off), and automatic cycle reset after sleep/lock/blackout.
- **Maintenance & Diagnostics:** On-demand Image-Retention / Stuck-Pixel Sweep (with explicit non-routine wear warning, auto-hiding HUD, and ESC abort) + 12-Slide Burn-In & Grey-Uniformity Inspector.
- **Experimental Software Pixel-Shift (Opt-In, Default OFF):** Gentle 8-step work-area-clamped orbit for eligible standard non-maximized windows with automatic coordinate restoration.

## Safety & Emergency Controls

- **Global Emergency Hotkey:** `Ctrl + Alt + Shift + O` — immediately clears all overlays, stops sweeps, restores hardware backlight brightness, and restores pixel-shifted windows.
- **Screen-Capture Privacy:** Overlays use `WDA_EXCLUDEFROMCAPTURE` by default (toggleable in Settings).
- **Tray-First:** Launches dashboard when opened manually; `--minimized` starts straight to the system tray (optional Windows startup toggle).
- **No Admin Required & Zero OEM ACPI Hacks:** Runs as standard user (`asInvoker`) using documented Windows APIs (plus the standard Explorer `SHELLDLL_DefView` command `0x7402` for the optional Hide Desktop Icons toggle).

## Build, Test & Publish

Requires the **.NET 9 SDK** (zero external NuGet packages — builds 100% offline).

```powershell
# Build solution
dotnet build OledCare.sln -c Release

# Run unit tests & read-only live Windows API smoke checks
dotnet run --project tests\OledCare.Tests\OledCare.Tests.csproj -c Release

# Publish lightweight framework-dependent executable (~2-5 MB)
dotnet publish src\OledCare.App\OledCare.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\OledCare

# Optional: verify startup & clean shutdown without flashing UI
.\publish\OledCare\OledCare.exe --smoke-test
```

## Deploying to Your OLED Laptop

- If the laptop has the **.NET 9 Desktop Runtime** installed, copy `publish\OledCare\OledCare.exe` and run it directly.
- If you want zero prerequisites on the laptop, publish once with `--self-contained true` instead.
- On first launch, check the **Displays** tab to confirm your internal OLED panel is detected (or toggle it manually) and run a quick check of WMI backlight dimming, AC/Battery switching, and HDR appearance.
