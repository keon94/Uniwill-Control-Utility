# Codebase Map

## Top-level layout

```text
.
├── .github/                  CI (workflow validating build/pack)
├── build/                    pack.ps1, uninstall-shim/, updater-shim/ (framework-csc shims)
├── docs/                     Protocol research (ACPI dumps, EC notes) + EC probe tools
│                             (FanDiagnostic, BatteryDiagnostic: read-only, run elevated)
├── screenshots/              README screenshots
├── wiki/                     Maintainer and contributor documentation
├── UCU.Core/                 Pure domain: EC encodings, validation, GuardianPolicy,
│                             PresetArbiterPolicy, NvramWritePolicy
├── UCU.Contracts/            Verbs, envelope, DTOs, frame codec, capability interfaces, JSON context
├── UCU.Client/               EngineClient RPC + capability proxies (the app's only EC path)
├── UCU.Hardware/             IEcVendor, ILaptopEc (what the engine needs from an EC) and access that
│                             fits any laptop; engine-only assembly
├── UCU.Platform/             IVendor, and what UCU has to know about a laptop (Machine, Chassis,
│                             Devices: what the app drives itself); no vendor names
├── Vendors/                  UCU.Vendors.Uniwill defines each laptop model; UCU.Vendors.Uniwill.Ec
│                             drives their EC (UniwillEc, \\.\ACPIDriver) and is engine-only;
│                             UCU.Vendors.Uniwill.Devices has the lighting, the Performance button
│                             and the LCT liquid cooler
├── UCU.Storage/              Data access layer: IConfigStore and its SQLite store (ucu.db)
├── UCU.Engine/               The UCUEngine service (pipe server, dispatcher, queues, gate,
│                             firmware-variable guard, watchdog, AppSupervision, AppSessionLauncher,
│                             EngineInstaller)
├── UCU.*.Tests/              Core/Contracts/Hardware/Engine test projects
├── Uniwill Control Utility/  WPF UI (asInvoker)
│   ├── Assets/               Images, PawnIO modules, RTSS and stress-test payloads
│   ├── Helpers/              WPF converters and behaviors
│   ├── Localization/         22 embedded translation JSON files
│   ├── Models/               Settings, protocol frames, curves, SKU and device models
│   ├── Properties/           Generated settings, kept in the config store
│   ├── Scripts/              CPU/GPU/system backends, ElevatedProcess, misc helpers
│   ├── Services/             Device sessions, EC proxies/telemetry, engine lifecycle, profiles
│   ├── ViewModels/           MVVM state for selected surfaces
│   ├── Views/                WPF controls, pages, windows and overlay
│   ├── App.xaml(.cs)         Process composition and lifecycle
│   └── Uniwill Control Utility.csproj
├── Uniwill Control Utility.Tests/
├── LICENSE
├── README.md
└── Uniwill Control Utility.sln
```

`UCU.Guardian` (the user-mode watchdog) and `UCU.Bridge` (the dev in-process EC bridge) were deleted when the engine service took over supervision and became the single EC path; the uninstall shim still cleans up their leftovers.

## Entry and composition files

| File | Role |
| --- | --- |
| `App.xaml` | WPF resources, startup/exit exception wiring. |
| `App.xaml.cs` | Logging, prerequisites, host/DI composition (RPC proxies for EC capabilities), single-instance, detection, task migration, shutdown. |
| `app.manifest` | **asInvoker** execution level, Windows compatibility, Per-Monitor DPI, long paths. |
| `UCU.Engine\Program.cs` | Engine entry: service host, `--console`, `--install-engine`, `--uninstall-engine`. |
| `UCU.Engine\EngineHostFactory.cs` | Service graph shared by installed service, console runs and in-process tests. |
| `ApplicationHostService.cs` | Creates and activates the main window when the Generic Host starts. |
| `MainWindow.xaml(.cs)` | Navigation shell, tray, power/resume handling, startup application of persisted state. |

## Engine file guide

| File | Purpose |
| --- | --- |
| `EnginePipeServer.cs` | Accepts pipe connections, reads/writes length-prefixed frames. |
| `EngineDispatcher.cs` | Verb lookup, protocol-version check, exception→error-code mapping. |
| `EngineDomainQueues.cs`, `SerialExecutor.cs` | Per-domain FIFO executors, depth/timeout limits. |
| `EcEngineGate.cs` | EC engine init/availability, `\\.\ACPIDriver` handle lifetime. |
| `NvramWriteGuard.cs` | Allows a firmware-variable write only for the GUID family in `NvramWritePolicy`. |
| `Verbs/*.cs` | The verb handlers per domain (fan, power, mux, keyboard, battery, gpu, telemetry, engine). |
| `EngineWatchdog.cs` | Fail-fast on wedged queues. |
| `AppSupervision.cs`, `AppSessionLauncher.cs` | Crash relaunch of the app into the user session. |
| `EngineInstaller.cs` | `sc` install/uninstall/self-heal passes, service DACL. |
| `PipeSecurityBuilder.cs` | Pipe DACL SDDL. |
| `Laptop.cs`, `EnginePaths.cs` | The laptop and the vendor whose EC code drives it, log/flag paths. |

## App service groups

| Group | Files | Purpose |
| --- | --- | --- |
| EC via engine | `EcTelemetryService`, `EngineLifecycle`, `EcPlatformResolver`, `EcDriverDetectionService`, `EcSmartFanControl` | Telemetry cache over RPC proxies, engine install/start, platform identity, driver prerequisite, smart-fan loop (writes via capabilities). |
| Platform hardware | `HardwareMonitoringService`, `GpuInventoryService`, `ThisLaptop` | Telemetry leases and identity (app-side). |
| Lighting | `LightingApplier`, `LightingProfiles`, `BetterRgbStreamService` | Saved settings onto the vendor's `ILaptopLighting`, profiles, and frames rendered by UCU. |
| Peripheral sessions | `FlydigiCoolerHidService`, `FlydigiCoolerBleService`, `HydroUIService` (the link itself: `LctCooler` in `UCU.Vendors.Uniwill.Devices`) | Transport lifecycle and commands. |
| Smart control | `EcSmartFanControl`, `FlydigiSmartControl`, `FlydigiBs1SmartControl` | Temperature-driven periodic control. |
| Profiles | `PresetArbiter`, `PresetProfileApplier`, `AdaptivePresetManager`, `PresetBackupService`, `DeviceApplier`, `PowerContractStore`, `PowerGuardianService` | Intent arbitration (serialization, boot grace, Adaptive ownership, debounce), profile storage, translation, application, override, import/export, and the persisted applied-power contract with its opt-in drift-healing guardian. |
| Overlay/performance | `OverlayManagerService`, `OverlayState`, `OverlaySettingsStore`, `Performance/*` | Overlay lifecycle, which overlay the app in front gets, telemetry and FPS sources. |
| App support | `LocalizationService`, `PawnIoDetectionService`, `ScheduledTaskService`, `LastAppliedSettingsService`, `Scripts/Misc/ElevatedProcess` | Translation, prerequisites, autostart task, last-applied state, per-operation elevation. |

## Backend scripts (app-side)

- `Scripts/AMD Backend/` — PawnIO modules + Ryzen SMU mailbox.
- `Scripts/Intel Backend/` — PawnIO modules, MSR/MCHBAR tuning.
- `Scripts/GPUs/NVIDIA/` — MUX detection, NVAPI/NVML, power/clock and V-F curve logic.
- `Scripts/Misc/` — logging, cached system data, WMI discovery, display operations (mode/refresh, ICC association + imported profiles, WDDM brightness), `HardwareManagement` (elevated PnP flows), `NvramAccess` (NVRAM routes: engine-first, local fallback with the 50-series door handshake), notifications.
- `RyzenAdj_To_UCU.cs` — shared command interpreter for AMD/Intel/NVIDIA/display/Windows-power options.

## Presentation surfaces

| Page/window | Main responsibility |
| --- | --- |
| Dashboard | Device identity and hardware snapshots. |
| Presets | Built-in/custom CPU and GPU profiles, V-F curves, backup/import. |
| Adaptive | Per-game profiles and selected-domain overrides. |
| Automations | AC, battery and resume profile selection; Power Tuning Guardian opt-in toggles; keyboard shortcuts (chord -> vetted action, dispatched from the overlay's hook). |
| Display | GPU mode/MUX, iGPU power saving, MiniLED, panel refresh, ICC profile association + import/export, display brightness. |
| About | Update controls, third-party libraries, and the one-click diagnostics bundle. |
| Fan Control | EC curves, turbo, split/unified modes, smart fan mode. |
| Keyboard / Light Bar | Named lighting profiles; HID per-key editor + EC effects. |
| Battery | Charge modes (engine verbs) and telemetry. |
| Flydigi Cooler / Watercooler | HID/BLE devices, fan/RGB/curve control. |
| Overlay Settings | Overlay metrics, appearance, placement, hotkeys. |
| Settings | Preferences, update controls, autostart, backup/import, diagnostics, system details. |

## Size and concentration

The app projects contain about 60,800 C# lines and 14,500 XAML lines; the engine-era libraries add 5,700 and the test projects 4,300. Across app and library code, 35 source files exceed 500 lines, 20 exceed 1,000, 12 exceed 1,500, and 6 exceed 2,000.

| File | Approximate lines |
| --- | ---: |
| `Views/Windows/MainWindow.xaml.cs` | 2,983 |
| `Views/Pages/FlydigiCooler.xaml.cs` | 2,897 |
| `Views/Pages/Keyboard.xaml.cs` | 2,731 |
| `Services/FlydigiCoolerHidService.cs` | 2,439 |
| `Views/Pages/Adaptive.xaml.cs` | 1,975 |
| `Views/Pages/Presets.xaml.cs` | 1,488 |
| `Views/Pages/FanControl.xaml.cs` | 1,397 |

## Generated and bundled content

- `Properties/Settings.Designer.cs` is generated from `Settings.settings` (the legacy `GuardianEnabled` entry is kept for schema stability and cleared by `App.RetireGuardianTask`).
- Localization JSON files are embedded resources.
- PawnIO modules, native DLLs, the RTSS bridge and the AVX2 stress helper ship in the app root (the RyzenSmu loader resolves the `.bin` modules there).
- The engine's payload closure is staged in `Service\` (see [Dependency inventory](dependency-inventory.md)).

[Back to documentation index](../README.md)
