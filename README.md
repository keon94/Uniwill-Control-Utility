# Uniwill Control Utility (keon94 fork)

A Windows control center for laptops on the Uniwill chassis (XMG, PCSpecialist, Tuxedo, Mechrevo, Eluktronics and others). It replaces the maker's own tool for performance presets, CPU and GPU tuning, fans, RGB, battery and liquid cooling.

This is a fork of [Uniwill-Control-Utility](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility), and most of the app is upstream's work. **[Upstream's README](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility#readme) describes the features both share.** This page covers what is different here. The fork contains everything in upstream 0.9.16.

<img src="screenshots/Adaptive.png" alt="Adaptive Mode, with a base preset and overrides" width="600">

Related project on Linux: [OpenChassis](https://github.com/keon94/OpenChassis).

## What this fork adds

- **Presets for air and water.** Office, Gaming and Turbo each hold any number of named presets, in place of upstream's five Custom slots. Each preset has separate Air and Water settings, and UCU switches between them when the liquid cooler connects or disconnects.
- **Cooling curves you draw.** The liquid cooler's Smart Mode follows your own fan and pump curve, with adjustable hysteresis. Save as many named fan and cooling curves as you like, and let a preset pick the ones it runs with.
- **Adaptive Mode, rebuilt.** A game gets its own settings only while it runs, whichever page is open. Add any `.exe` or folder, and remove the games you don't want handled.
- **External GPU tuning.** mVolt+ can own the GPU, with each preset applying one of its profiles.
- **Recovery.** After a crash, UCU starts in Office (Default) instead of the tuning that may have caused it. GPU tuning lost to a driver reset is applied again. A warning sign in the title bar lists what failed in the last preset switch, and **Reset dGPU** and **Reset iGPU** in Settings restart a stuck GPU.
- **CPU Throttling Prevention.** A CPU held at its power or temperature limit can fall to 0.6 GHz. When that happens, UCU raises the limit step by step, up to a maximum you set in the preset, or runs the CPU fan faster, up to a second curve you draw over its fan curve. Once the clock holds, it all goes back. AMD only, off by default.
- **A live Logs page**, with search.
- **Base preset and overrides per game.** A game runs over a preset you choose. Each section has an **Override** switch: off, it shows the preset's values; on, the game has its own.
- **Parent Mode.** Instead of a preset, a game can run over the settings of a folder entry that holds it: with "Games" set up for `C:\Games`, every game in it can inherit from "Games" and override only what differs.
- **CPU affinity per game**, by logical processor and CCD.
- **An overlay per game.** A game or app can have its own overlay and metrics, or none, while every other app keeps the Overlay page's.
- **More overlay metrics**: the active preset, the fans' RPM, what limits the GPU (PerfCap reason), GPU voltage and memory temperature, and, while HWiNFO64 runs, the CPU VRM and GPU hotspot temperatures, CPU voltage and current, and GPU input current.
- **A CPU frequency window** per preset or game: lowest and highest clock.
- **Lighting profiles** for the keyboard and the light bar, which presets and games pick by name.
- **More on the Overview page**: health, temperature and load of each internal drive, the battery's energy, rate and time left, and the GPU's power state, memory clock and VRAM.
- **Section switches in presets**, to leave power limits, frequency or Curve Optimizer at the system's defaults.
- **Copy from** another preset in the per-core Curve Optimizer.
- **One settings database**, in place of separate config files.

The release notes have the full lists, including fixes: [0.13.0](docs/release-notes/v0.13.0.md), [0.12.0](docs/release-notes/v0.12.0.md), [0.11.2](docs/release-notes/v0.11.2.md), [0.11.1](docs/release-notes/v0.11.1.md), [0.11.0](docs/release-notes/v0.11.0.md) and [0.10.0](docs/release-notes/v0.10.0.md).

## What it removes or changes

- **Selecting a preset only shows it.** **Apply** runs it. Fan Control and Hydro UI also wait for **Apply**, and have **Undo**. The tray still applies at once.
- **Adaptive Mode has no start button and no "Default" entry.** With no listed game running, it changes nothing.
- **The laptop's Performance button switches between Office, Gaming and Turbo**, and runs the preset you last used in each. It no longer walks through every preset.
- **A laptop UCU doesn't know gets no hardware writes to its embedded controller.** The options that need it are grayed out.
- **The "GPU clock control" setting is gone.** Choosing App-based or External GPU tuning replaces it.
- **A Default preset puts back the system's own Curve Optimizer**, as the BIOS set it, so an undervolt applied by UCU doesn't stay active.

## Before you install

> **Use it at your own risk.** UCU writes to your laptop's embedded controller, CPU and GPU. There is no warranty, and it is not affiliated with any laptop or cooler brand.

This fork is developed and tested on one laptop: an Eluktronics HYDROC-16 G2 (Ryzen 9 9955HX3D, RTX 5090) with the LCT22002 liquid cooler. Upstream lists [the laptops it was tested on](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility#which-hardware-has-this-tool-been-tested-on); this fork's changes have not been tested on those.

| You need | For |
| --- | --- |
| Windows 11 x64, build 22621 or newer | Everything |
| `UWACPIDriver.sys` in `C:\Windows\System32\drivers` | Everything. It comes with your laptop's own control center and stays after you uninstall that. UCU does not ship it. |
| [PawnIO](https://pawnio.eu/) | CPU tuning |
| [RivaTuner Statistics Server](https://www.guru3d.com/download/rivatuner-statistics-server-download/) | The game overlay |
| mVolt+ | External GPU tuning (optional) |

## Install

Run **Uniwill-Control-Utility-win-Setup.exe** from [Releases](https://github.com/keon94/Uniwill-Control-Utility/releases). It adds the .NET 10 Desktop Runtime if it is missing. To update, run the newer one over the installed copy. To remove UCU, use Windows Settings → Apps, not the folder: that also removes its service.

- **SmartScreen may warn**, because the files are unsigned.
- **A UAC prompt at every launch, or an empty dashboard,** usually means a security suite is blocking UCU's service. Allow both `Uniwill Control Utility.exe` and `Service\Uniwill Control Utility Engine.exe`, under `C:\Program Files\Uniwill-Control-Utility\current`, as applications. Excluding the folder is not enough.
- **0.11 and newer do not read the settings of 0.10.0 or older.** Export a backup in 0.10.0 before you update, and import it afterwards: [the steps](docs/release-notes/v0.11.0.md#updating-from-0100).

Something wrong? [Open an issue here](https://github.com/keon94/Uniwill-Control-Utility/issues), not upstream, unless upstream's version does it too.

## Build

With the .NET 10 SDK on Windows 11 x64:

```powershell
dotnet build '.\Uniwill Control Utility.sln' -c Release
dotnet test '.\Uniwill Control Utility.sln' -c Release
```

The [developer guide](wiki/operations/developer-guide.md) covers running a local build and packaging. The [wiki](wiki/README.md) covers the architecture and device protocols.

## Credits and license

- **[Uniwill Control Utility](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility)** and its contributors: the app this fork is built on. It is itself built on [UXTU](https://github.com/JamesCJ60/Universal-x86-Tuning-Utility).
- **The projects behind the device support** are credited in [upstream's README](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility#credits) and [docs/device-protocol-references.md](docs/device-protocol-references.md).
- **Extended architecture orchestration and reviews** done by Keon Amini.
- **AI:** this fork's changes were written with Claude Code. Upstream has [its own note](https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility#ai-disclaimer).

Licensed under the [GNU GPL v3.0](LICENSE), like upstream.
