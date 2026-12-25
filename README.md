<div align="center">

# OledCare

**Lightweight, zero-dependency, vendor-agnostic .NET 9 WPF preventive OLED protection suite for Windows 10/11 laptops and multi-monitor setups.**

[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078D4?style=flat-square&logo=windows11&logoColor=white)](https://github.com/IFanX23/OledCare)
[![.NET](https://img.shields.io/badge/.NET-9.0%20WPF-512BD4?style=flat-square&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)
[![Dependencies](https://img.shields.io/badge/dependencies-zero-10B981?style=flat-square)](#build-test--publish)
[![Version](https://img.shields.io/badge/version-1.2.0-1F2937?style=flat-square)](#build-test--publish)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue?style=flat-square)](LICENSE)

[Features](#features) · [Colour Themes](#colour-themes) · [Safety & Controls](#safety--emergency-controls) · [Known Limitations & HDR Notes](#known-limitations--hdr-notes) · [Build & Publish](#build-test--publish) · [License](#license)

![OledCare Dashboard](docs/dashboard.jpg)

</div>

---

## Features

- **Per-Display OLED Targeting:** Mark individual monitors as OLED so dimming, idle blackout, focus dimming, and wear tracking run independently per display (handles negative multi-monitor coordinates and mixed Per-Monitor V2 DPI).
- **Idle Blackout & OLED Screensavers:** Pure `#000000` blackout, Minimal Drifting Clock, and Minimal Breathing Dots with separate **AC vs. Battery** timeout profiles and mouse-jitter deadzone filtering.
- **Progressive Dimming & Active-Window Focus Mode:** Smooth idle dim overlay, optional internal WMI / external DDC/CI hardware backlight dimming (restored automatically on wake or exit), and a strictly non-topmost background dim layer placed behind the foreground window.
- **Static-UI Guards (Reversible):** Toggle Windows Taskbar Auto-Hide, Desktop Icons, pure `#000000` solid BMP wallpaper, and Windows Dark Mode. Original settings are snapshotted **once** to `%AppData%\OledCare\original_windows_state.json` before the first change, with 1-click **Restore Original Windows Settings**.
- **Smart Auto-Pause Engine:** Pauses per display during fullscreen apps/games, active video/call audio sessions (Core Audio peak detection + `ES_DISPLAY_REQUIRED`), or user-managed process whitelist (`Pick Running App`), plus timed manual pause & Game Mode.
- **Usage & Wear-Risk Tracker + Rest-Cycle Reminders:** Tracks cumulative active minutes and empirical brightness-weighted wear (`pow(clamp(b, 10, 100) / 100, 1.5)`), 7-day bar chart, configurable rest reminder (default 4.0h), "Rest Display Now" (`SC_MONITORPOWER` off), and automatic cycle reset after sleep/lock/blackout.
- **Maintenance & Diagnostics:** On-demand Image-Retention / Stuck-Pixel Sweep (with explicit non-routine wear warning, auto-hiding HUD, and ESC abort) + 12-Slide Burn-In & Grey-Uniformity Inspector.
- **Experimental Software Pixel-Shift (Opt-In, Default OFF):** Gentle 8-step work-area-clamped orbit for eligible standard non-maximized windows with automatic coordinate restoration.
- **9 Live-Switching Colour Themes:** Choose from 6 true-black `#000000` OLED themes, 2 soft-dark anti-smear themes, and *Soft Daylight* in **Settings** (see [Colour Themes](#colour-themes) below).

## Colour Themes

| Theme | Category | Background | Accent | Description |
| --- | --- | --- | --- | --- |
| **OLED Emerald** *(Default)* | True-Black OLED | `#000000` | `#10B981` | Pure pixel-off black with emerald accents |
| **OLED Sapphire** | True-Black OLED | `#000000` | `#38BDF8` | Pure pixel-off black with cyan-blue accents |
| **OLED Amethyst** | True-Black OLED | `#000000` | `#A855F7` | Pure pixel-off black with vivid violet accents |
| **OLED Amber** | True-Black OLED | `#000000` | `#FBBF24` | Warm low-blue palette to reduce blue subpixel wear |
| **OLED Crimson** | True-Black OLED | `#000000` | `#F43F5E` | Night-vision ruby-rose palette for dark rooms |
| **OLED Monochrome** | True-Black OLED | `#000000` | `#E4E4E7` | Minimal silver-white monochrome on pure black |
| **Midnight Slate** | Soft Dark | `#0D1117` | `#2DD4BF` | Cool slate surfaces with frost-teal accents (reduces OLED black-smearing) |
| **Warm Charcoal** | Soft Dark | `#131114` | `#FB923C` | Warm charcoal surfaces with peach-gold accents |
| **Soft Daylight** | Light | `#F1F3F6` | `#047857` | Low-glare light theme for bright rooms or secondary LCD monitors |

- Pick themes live from **Settings → Appearance & Colour Theme** (saved as `ColorTheme` in `%AppData%\OledCare\settings.json`; restored to **OLED Emerald** via **Reset OledCare Defaults**).
- Switching updates the dashboard UI, Windows title bar (DWM caption and light/dark mode), system tray icon and menu, Breathing Dots screensaver accent, and Uniformity Inspector HUD accent in real time while keeping dim and blackout overlays strictly pure `#000000`.
- All 9 themes are covered by automated unit tests verifying WCAG AA (≥ 4.5:1) contrast, frozen resources, and distinct chart bar colours.

## Safety & Emergency Controls

- **Global Emergency Hotkey:** `Ctrl + Alt + Shift + O` — immediately clears all overlays, stops sweeps, restores hardware backlight brightness, and restores pixel-shifted windows.
- **Screen-Capture Privacy:** Overlays use `WDA_EXCLUDEFROMCAPTURE` by default (toggleable in Settings).
- **Tray-First & Resilient Windows Startup:** Launches dashboard when opened manually; optional **Start with Windows** (`HKCU\...\Run`, no admin required) supports minimized vs. Dashboard launch mode, cancellable sign-in startup delay (`0–60s`, cancelled immediately if you open OledCare manually), silent tray launch without notification balloons, Task Manager `StartupApproved` disabled-state detection, moved-executable path repair, a checkable tray menu toggle, and a dismissible first-run Dashboard banner.
- **No Admin Required & Zero OEM ACPI Hacks:** Runs as standard user (`asInvoker`) using documented Windows APIs (plus the standard Explorer `SHELLDLL_DefView` command `0x7402` for the optional Hide Desktop Icons toggle).

## Known Limitations & HDR Notes

> [!NOTE]
> **Windows HDR & Dim Overlays:** Translucent dim and focus-dim overlays are composited by DWM as SDR layers and may dim SDR vs. HDR content differently depending on your Windows **SDR content brightness** slider and GPU driver. Pure `#000000` Blackout still turns OLED pixels off cleanly — set **Dim Delay = `0s`** in a profile if you prefer jumping straight to blackout while HDR is enabled.

> [!IMPORTANT]
> **Hardware Backlight Dimming (WMI / DDC/CI):** Internal WMI brightness control can be disabled or ignored by OEM drivers while HDR is active, and external DDC/CI requires DDC/CI to be enabled in the monitor's OSD (some USB-C docks and KVMs block DDC/CI passthrough). When unavailable, OledCare gracefully falls back to software overlays and uses each display's **Nominal Brightness** slider for wear estimates.

- **Elevated Windows & Protected (DRM) Content:** Because OledCare runs as a standard user (`asInvoker`), overlays cannot appear above UAC prompts or the secure desktop, and experimental **Software Pixel-Shift** intentionally skips elevated, fullscreen, snapped, and Windows shell windows.
- **Software Sweeps vs. Panel Hardware Refresh:** Manual retention sweeps are non-routine diagnostics and do not replace your panel's built-in hardware TCON pixel compensation. Use **Rest Display Now** or normal sleep/standby to let hardware compensation run.
- **Hide Desktop Icons Guard:** Uses Explorer's `SHELLDLL_DefView` command (`0x7402`). If Windows Explorer restarts or a custom shell is running, click **Refresh** in **Static-UI Guards** to re-sync.

## Data Files

Stored in `%AppData%\OledCare\` (accessible via **Settings → Open Data Folder**):

| File | Purpose |
| --- | --- |
| `settings.json` | Protection profiles, display OLED overrides, process whitelist, startup preferences, and `ColorTheme` |
| `usage_stats.json` | Per-display active minutes, brightness-weighted wear, and 30-day history |
| `original_windows_state.json` | One-time backup snapshot taken before changing Static-UI Guards |
| `oled_black.bmp` | Generated pure `#000000` 16×16 wallpaper bitmap used by the OLED Wallpaper guard |

## Build, Test & Publish

Requires the **.NET 9 SDK** (or newer SDK with `net9.0-windows` targeting packs; zero external NuGet packages — builds offline).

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

## License

OledCare is free software licensed under the **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)**.

You may redistribute and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This program is distributed in the hope that it will be useful, **without any warranty**; without even the implied warranty of merchantability or fitness for a particular purpose. See the [LICENSE](LICENSE) file (or [gnu.org/licenses/gpl-3.0](https://www.gnu.org/licenses/gpl-3.0.html)) for the full text.
