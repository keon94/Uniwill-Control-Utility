# Project Overview

## Purpose

OpenChassis for Windows (OCW) replaces a laptop maker's own control center: performance presets, cooling, lighting, battery, peripherals, telemetry and per-game settings.

Its goal is to work across makers. The app asks a vendor what a laptop can do, through typed C# interfaces, and grays out what the vendor does not provide. The vendor that exists today is Uniwill, whose designs are sold under several brands; every other laptop gets the generic vendor. See [Vendors](../architecture/hardware-integration.md#vendors) and [Supported hardware](supported-hardware-and-features.md).

It follows [OpenChassis for Linux](https://github.com/keon94/OpenChassis), but feature parity is not a goal. The two systems give different access to the hardware: on Windows the maker's ACPI driver, PawnIO and NVAPI, where Linux has kernel drivers and sysfs. The Linux version describes a laptop's firmware in data files; this one keeps it in code, for strong typing.

## Shape

- **The app** (`OpenChassis`) is a WPF program without administrator rights. Its pages hold much of the interaction logic; the view models cover the main window, the dashboard, the settings and the overlay.
- **The engine** (`OpenChassis.Engine`) is a LocalSystem service. It alone touches the embedded controller and the privileged CPU and GPU paths.
- **Settings** are in one SQLite database.

The [system architecture](../architecture/system-architecture.md) and the [codebase map](../architecture/codebase-map.md) have the details.

## Names

| Where | Name |
| --- | --- |
| Documentation | OpenChassis for Windows, OpenChassisW or OCW |
| Code, files, folders, the service and the app itself | OpenChassis |
| Repository | `keon94/OpenChassisW` |

## Origin

The code began in 2022 as Universal x86 Tuning Utility (UXTU), became Uniwill Control Utility (UCU) in 2026, and was forked from UCU 0.9.16. Releases up to 0.13.0 carried the UCU name; 1.0.0 is the first one as OpenChassis. Some inherited UXTU abstractions are still in the code.

Every in-app link and the update check point at this repository (`Services/ProjectRepository.cs`), and so do the Add/Remove Programs links (`build\msi-edit\MsiEdit.cs`).

Source comments and the protocol documents name the projects they learned from, such as PawnIO/ZenStates, UCC, tuxedo-drivers and MechControl. That explains where code came from; it does not prove that every device path was tried in this version.

[Back to documentation index](../README.md)
