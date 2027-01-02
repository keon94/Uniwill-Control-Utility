# Developer Guide

## Development baseline

| Requirement | Current project expectation |
| --- | --- |
| Operating system | Windows 11 or compatible Windows version with build-22621 APIs |
| SDK | .NET 10 SDK with Windows Desktop workload/reference packs |
| Target framework | `net10.0-windows10.0.22621.0` |
| Language | C# language version 10 |
| UI | WPF, WPF UI 4.3, selected Windows Forms APIs |
| Architecture | Develop with x64 when exercising native and hardware paths |
| Native prerequisite | Microsoft Visual C++ 2015-2022 Redistributable, x64 or x86 detection accepted by startup |
| Driver/module prerequisite | PawnIO for AMD/Intel low-level controls |
| Optional runtime | RTSS for the preferred FPS source; ETW is the fallback |

The application manifest requests administrator elevation. A normal debugger launch therefore prompts for elevation or requires an elevated IDE/terminal.

## Build, test and package

The whole path, from a fresh clone to an installer, in the order you need it.
Run everything from the repository root in PowerShell 7.

### What you need

| For | Install |
| --- | --- |
| Building and testing | Windows 11 x64, Git, and the .NET 10 SDK (the tree is built with `10.0.405`; check with `dotnet --version`) |
| Running the app or deploying a build | A terminal run as administrator: the app's manifest asks for elevation, and the deploy script stops a service |
| Packaging | `vpk` (Velopack), pinned in `dotnet-tools.json`; `dotnet tool restore` installs it. The .NET Framework `csc.exe` that ships with Windows, which `pack.ps1` uses to compile the uninstall shim and its MSI editor. `TlbImp.exe`, from the **.NET Framework 4.8 SDK**. That is not the .NET SDK (`dotnet`), which has no `TlbImp`. Get it as the ".NET Framework 4.8 SDK" component of Visual Studio or its Build Tools (`winget install Microsoft.VisualStudio.2022.BuildTools --override "--passive --add Microsoft.Net.Component.4.8.SDK"`), or as the ".NET Framework 4.8.1 Software Development Kit" feature of the Windows SDK installer. The script looks under `C:\Program Files (x86)\Microsoft SDKs\Windows\*\bin\NETFX*\x64\` and on `PATH`, needs it once, and caches its output in `build\msi-edit\obj` |

The repository pins no SDK with `global.json`. Record the exact SDK version when diagnosing a build difference.

### 1. Clone and restore

```powershell
git clone https://github.com/keon94/OpenChassisW.git
Set-Location 'OpenChassisW'
dotnet restore '.\OpenChassis.sln'
```

### 2. Build

```powershell
dotnet build '.\OpenChassis.sln' -c Release
```

This builds the app, the engine service (`OpenChassis.Engine`), the shared libraries (`OpenChassis.Client`, `OpenChassis.Contracts`, `OpenChassis.Core`, `OpenChassis.Hardware`), the vendor projects and the test projects. The tree builds with 0 errors and about 125 existing warnings; a change should not add warnings.

### 3. Test

```powershell
dotnet test '.\OpenChassis.sln' -c Release
```

| Suite | Covers | Time |
| --- | --- | --- |
| `OpenChassis.Tests` | The app: presets, pages' logic, localization parity | seconds |
| `OpenChassis.Core.Tests` | Pure logic: power policy, EC codecs, supervision | seconds |
| `OpenChassis.Contracts.Tests` | The app–engine pipe contract | seconds |
| `OpenChassis.Hardware.Tests` | Hardware layer against fakes | about 2 min |
| `OpenChassis.Engine.Tests` | The engine host end to end over a real pipe | about 2.5 min |

To run one suite while working, pass its project, and `--filter "FullyQualifiedName~Presets"` to narrow it further. `TelemetryDumpVerbTests.DumpState_IsReadOnly` in the engine suite is timing-sensitive under a loaded machine; if it alone fails, run it again on its own before treating it as a regression.

`LocalizationParityTests` fails the app suite when visible text is not a localization key: see [Localization workflow](#localization-workflow).

### 4. Try a build on the laptop

Hardware paths need the installed layout: the `OpenChassisEngine` service is registered against the install folder, so test a change by deploying it over an installed copy rather than running it from `bin`.

```powershell
.\build\deploy-local.ps1             # publish, replace the installed copy, restart, launch
.\build\deploy-local.ps1 -NoLaunch   # same, without starting the app
```

The script publishes into `artifacts\publish`, stops the app and the `OpenChassisEngine` service, copies the build over `C:\Program Files\OpenChassis\current`, then starts the service and the app. It keeps the version number and never touches settings, presets or logs (`%LOCALAPPDATA%\OpenChassis`, `%APPDATA%\OpenChassis`). It needs one install from an MSI of the same version first (step 5), so the service exists.

To edit OCW's settings files by hand, stop the service first (`sc.exe stop OpenChassisEngine`), then the app. The engine's guardian relaunches a killed app within seconds, and the relaunched app writes what it loaded back over your edits.

### 5. Package a release

```powershell
dotnet tool restore
.\build\pack.ps1
```

Bump `<Version>` in `Directory.Build.props` first: it is the one version for every project, and must be three parts (`0.9.17`). `pack.ps1`:

1. publishes the app framework-dependent for `win-x64` into an emptied `artifacts\publish`. Not single-file: the native DLLs are loaded from the exe's folder. Do not use the csproj's `SelfContained=true` single-file publish for anything you ship.
2. checks the payload and stops on: a missing native file, an engine older than the app or with another version, or an assembly from a retired project.
3. compiles `Uninstall.exe` into the layout and runs `vpk pack` for a per-machine MSI.
4. edits the MSI so its Add/Remove Programs entry runs `Uninstall.exe`. Without `TlbImp.exe` the script stops here, after `vpk` has already written `Releases\`: that MSI is unfinished, so delete `Releases\` and do not ship it.

The output lands in `Releases\`:

| File | What it is |
| --- | --- |
| `OpenChassis-win.msi` | The installer. Double-click it, or `msiexec /i OpenChassis-win.msi`; add `VELOPACK_INSTALLDIR="D:\OpenChassis"` for another folder |
| `OpenChassis-win-Setup.exe` | Adds the .NET 10 Desktop Runtime when missing, then runs the MSI it carries |
| `*-full.nupkg` | The raw Velopack package, for inspection |

Installing the MSI over an older version upgrades it in place and keeps settings. To publish a release, push a tag `vX.Y.Z`; the workflow does the packaging. See [Release Process](release-process.md).

## Solution and project conventions

- The app, its engine service and their shared libraries are separate projects, each library with an xunit test project.
- Nullable reference types are enabled.
- Unsafe blocks are enabled for native/system interaction.
- Debug configurations explicitly enable optimization.
- The source uses both Newtonsoft.Json and System.Text.Json.
- Generated settings live in `Properties/Settings.Designer.cs`; change `Settings.settings` instead.
- Embedded localization resources are loaded from `Localization/*.json`.
- WPF code-behind is an established pattern; new coordination logic should nevertheless prefer focused services when it is not inherently view-specific.

## Local run checklist

1. Build x64 Debug.
2. Confirm `ACPIDriverDll.dll`, PawnIO modules, SKU data, and native dependencies exist beside/in the output expected by the project.
3. Start from a terminal or IDE that can handle the elevation request.
4. On first run, confirm the prerequisite dialog results.
5. Start with diagnostic logging at Info before exercising a new hardware path.
6. Validate unsupported-device behavior as well as the target device.
7. Exit through the tray command when testing device teardown.

## Feature-oriented entry points

| Change type | Start with |
| --- | --- |
| Startup/composition | `App.xaml.cs`, `ApplicationHostService.cs`, `MainWindow.xaml.cs` |
| Built-in/custom presets | `Presets.xaml.cs`, `PresetProfileApplier.cs`, `CustomPreset.cs`, `ThisLaptop.cs` |
| Adaptive Mode | `Adaptive.xaml.cs`, `AdaptivePresetManager.cs`, `DeviceApplier.cs` |
| EC fan/battery/power | `UniwillECService.cs`, `FanControl.xaml.cs`, protocol docs |
| Keyboard, light bar | `LightingApplier.cs`, `Keyboard.xaml.cs`, `LightBar.xaml.cs`; the driver in `OpenChassis.Vendors.Uniwill.Devices/Ite8291`, keyboard protocol doc |
| Flydigi | HID/BLE services, protocol models, `FlydigiCooler.xaml.cs` |
| Hydro UI | `HydroUIService.cs`, `HydroUI.xaml.cs`; the driver in `OpenChassis.Vendors.Uniwill.Devices/Lct` |
| Monitoring/overlay | `HardwareMonitoringService.cs`, `Performance/*`, overlay view model/window |
| Localization | `LocalizationService.cs`, all 26 localization JSON files |

## Localization workflow

The English text is the key. When adding visible text:

1. Add or reuse the key in `en-US.json` (and `en-GB.json`).
2. Add the same key to all 26 catalogs: `LocalizationParityTests` fails the build's tests when a catalog lacks one, or when XAML text or a `LocalizationService.Get`/`Format` literal is not a key.
3. Use `LocalizationService.Get`/`Format` rather than hard-coded visible text.
4. Exercise right-to-left and longer-string layouts where applicable.
5. Verify JSON parsing and embedded-resource names during build.

## Native and protocol changes

For EC, HID, BLE, SMU, MSR, NVAPI, or WMI changes:

- Record device model, firmware, transport identifier, and before/after observations.
- Preserve required delays, activation handshakes, byte order, report sizes, and restore paths.
- Keep protocol constants in model/protocol types rather than duplicating byte values in page handlers.
- Separate transport state from UI state.
- Ensure suspend, resume, reconnect, navigation away/back, and process exit are covered.
- Update the corresponding file under [`wiki/protocols`](../protocols/device-communication-protocols.md).

## Formatting and generated output

The repository does not currently define an `.editorconfig`, formatter command, analyzer ruleset, or build-warning policy. Preserve the local style of touched files and keep formatting-only edits separate from behavior changes.

[Back to documentation index](../README.md)
