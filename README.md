# OpenChassis for Windows

One control center for laptops, in place of the maker's own: performance presets, CPU and GPU tuning, fans, lighting, battery and liquid cooling. OpenChassis for Windows (OpenChassisW, or OCW) aims to work across laptop makers, with each maker's hardware behind the same typed interfaces. So far it has been tested only on Uniwill, Tongfang, Eluktronics and Clevo laptops.

It follows [OpenChassis for Linux](https://github.com/keon94/OpenChassis). The two don't have the same features everywhere, because Windows and Linux give very different access to the hardware.

It began as a fork of [Uniwill Control Utility](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility) 0.9.16.

<img src="screenshots/Adaptive.png" alt="Adaptive Mode, with a base preset and overrides" width="600">

> **Use it at your own risk.** It writes to your laptop's embedded controller, CPU and GPU. There is no warranty, and it is not affiliated with any laptop or cooler brand.

## Features

- **Presets.** Office, Gaming and Turbo each hold as many named presets as you like, with separate settings for air and liquid cooling.
- **Adaptive Mode.** A game or app gets its own settings while it runs, over a preset or over the settings of its folder.
- **CPU.** Power and temperature limits, Curve Optimizer (whole CPU or per core), a frequency window, and CPU affinity per game. CPU Throttling Prevention steps in when a limit pulls the clock too low.
- **GPU.** NVIDIA power, clock offsets and voltage curve, set in the app or by a profile of mVolt+.
- **Cooling.** Fan and liquid cooler curves you draw, saved as named profiles.
- **Lighting, battery and display.** Keyboard and light bar profiles, charge modes, GPU display mode and refresh rate.
- **Monitoring.** A dashboard, an in-game overlay that each game can have its own version of, and a live log.
- **Recovery.** After a crash it starts in a safe preset, and it restores tuning lost to a driver reset.

## Design

- **Two processes.** The app runs without administrator rights. A Windows service, the engine, does everything that needs them, and the app reaches it over a local pipe with typed messages.
- **Vendors are code, not data files.** A vendor recognises its laptops and says what they can do through C# interfaces. A feature it doesn't provide is absent from the type, so a missing one can't be called by mistake.
- **An unknown laptop is safe.** It gets a generic vendor: nothing is written to its embedded controller, and the options that need the maker's support are grayed out. CPU tuning, GPU tuning and monitoring don't depend on the maker.
- **What you see is what is applied.** A preset changes everything it covers, and whatever it leaves to the system goes back to the machine's own values from startup.
- **One settings database**, in SQLite.

## Architecture

```mermaid
flowchart LR
    App["App (WPF)<br/>pages, presets, Adaptive Mode"] -- typed pipe messages --> Engine["Engine (service)<br/>checks and applies"]
    App --> Platform["Platform<br/>which laptop is this?"]
    Platform --> Vendors["Vendors<br/>Uniwill, generic"]
    Engine --> Hardware["Hardware<br/>CPU, GPU, embedded controller"]
    Hardware --> Vendors
    App --> Storage["Storage<br/>settings database"]
```

To support another maker, add a vendor: see [Vendors](wiki/architecture/hardware-integration.md#vendors). The [wiki](wiki/README.md) has the [system architecture](wiki/architecture/system-architecture.md), the [codebase map](wiki/architecture/codebase-map.md) and the device protocols.

## Install

Run **OpenChassis-win-Setup.exe** from [Releases](https://github.com/keon94/OpenChassisW/releases), on Windows 11 x64 (build 22621 or newer). Uninstall Uniwill Control Utility first if you have it: both control the same hardware. To remove OpenChassis, use Windows Settings → Apps.

- **CPU tuning** needs [PawnIO](https://pawnio.eu/), and the overlay needs [RivaTuner Statistics Server](https://www.guru3d.com/download/rivatuner-statistics-server-download/).
- **Uniwill and Tongfang laptops** need the driver `UWACPIDriver.sys`. It comes with the laptop's own control center and stays after you uninstall that.
- **A Windows prompt at every launch, or an empty dashboard,** usually means a security suite blocks the engine. Allow `OpenChassis.exe` and `Service\OpenChassis.Engine.exe`, in `C:\Program Files\OpenChassis\current`, as applications.

To build it, see the [developer guide](wiki/operations/developer-guide.md).

## Contributions

- **[Uniwill Control Utility](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility)** and its contributors: the app this one is built on, itself built on [UXTU](https://github.com/JamesCJ60/Universal-x86-Tuning-Utility). The projects behind the device support are listed in [device protocol references](docs/device-protocol-references.md).
- **Keon Amini:** architecture, direction, reviews and some of the code since the fork.
- **Claude Code:** most of the code since the fork.

Licensed under the [GNU GPL v3.0](LICENSE), like the original.
