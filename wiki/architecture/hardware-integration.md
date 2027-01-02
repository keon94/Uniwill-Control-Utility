# Hardware Integration

## Integration map

The processes split by privilege: the **engine service** owns the Embedded Controller (the only operation that made the old build require elevation); the **UI process** owns everything that runs at user privilege.

```mermaid
flowchart LR
    subgraph Engine[OpenChassisEngine service — LocalSystem]
        EC["ILaptopEc (UniwillEc)"] --> T[EcDriverTransport]
        T --> DRV[\\.\ACPIDriver]
        DRV --> ECHW[Uniwill embedded controller<br/>UWACPIDriver.sys on INOU0000]
    end
    App[UI app — asInvoker] -->|RPC verbs| Engine
    App --> Pawn[PawnIO device]
    Pawn --> SMU[AMD SMU]
    Pawn --> MSR[Intel MSR/MCHBAR]
    App --> NV[NvAPI / NVML]
    NV --> GPU[NVIDIA GPU driver]
    App --> HID[Windows HID]
    HID --> ITE[ITE 8291 keyboard]
    HID --> Fly[Flydigi BS2+]
    App --> GATT[Windows BLE/GATT]
    GATT --> BS1[Flydigi BS1]
    GATT --> LCT[LCT Hydro UI]
    App --> WMI[WMI]
    WMI --> OEM[System identity / MiniLED interface]
    App --> LHM[LibreHardwareMonitor]
    LHM --> Sensors[CPU, GPU, memory, battery sensors]
    LHM -.->|CPU temperature needs| Pawn
```

## Embedded controller (engine-owned)

`OpenChassis.Hardware\Ec\ILaptopEc.cs` is what the engine needs from a laptop's EC, without vendor names: a property per capability (fan curves, fan boost, performance modes, CPU power, GPU power, GPU MUX, battery, ...), null unless the vendor implements it. `UniwillEc` in `Vendors\OpenChassis.Vendors.Uniwill.Ec` implements it for Uniwill's laptops, one file per topic: the activation handshake, fan tables and PWM, turbo/boost fields, GPU power control and Dynamic Boost fields, platform power values, keyboard/light-bar operations, battery charge mode, and telemetry reads. It talks to `UWACPIDriver.sys` through the `\\.\ACPIDriver` device IOCTLs via `EcDriverTransport` (`IEcTransport`), which the hardware test suite replaces with a fake.

The engine exposes the EC as a **verb surface** — the domain verbs `fan`, `power`, `mux`, `keyboard`, `battery`, `telemetry` and the engine-management verbs — and the UI consumes it through the capability interfaces (`IFanCapability`, `IPowerCapability`, `IGpuMuxCapability`, `IKeyboardCapability`, `IBatteryCapability`, `IEcTelemetryCapability`, `IEngineCapability`) implemented as RPC proxies. The scope started EC-only, with SMU, Intel MSR and NVAPI left app-side; the privilege-gated rows have since moved one at a time, each for a documented reason: the sensor snapshot, the PnP device rows, NVRAM, the SMU/Intel mailboxes, MiniLED, the OEM takeover, and now the NVAPI **writes** (`gpu.apply_vf_curve`, `gpu.set_drs_preference` — an unelevated NVAPI clock/voltage write is refused with `NVAPI_INVALID_USER_PRIVILEGE`, so only the reads stay app-side, where they work unelevated and feed the curve editor).

Ordering and fault isolation are structural:

- One `SerialExecutor` FIFO queue per domain — a fan-curve write is ordered against every other fan write, and a slow write parks only its domain.
- `EcEngineGate` opens the driver on first use; when `UWACPIDriver.sys` is absent, every verb answers `HardwareUnavailable` and the UI disables EC features. The app's `EcDriverDetectionService` surfaces the prerequisite (driver file presence) up front.
- The engine watchdog fails fast on a queue wedged beyond 2 minutes; SCM recovery restarts the service.

### Vendors

A vendor is an `IVendor` (`OpenChassis.Platform`): `Identify(Machine)` gives the laptop's `Chassis`, or null when the laptop is not one of its own. `MachineReader` reads what the computer reports about itself, and `VendorSelection.For` picks the one vendor that recognises it. When none does, or more than one, the laptop gets the generic vendor. The app and the engine each pick, with the same rule.

| Vendor | Recognises | Supports |
| --- | --- | --- |
| `UniwillVendor` | The listed models, and any laptop with Uniwill's controller (ACPI device `INOU0000`) | What `UniwillEc` implements, and the devices of `UniwillDeviceVendor` |
| `GenericVendor` | Every other laptop | Nothing of the EC's, no lighting, no Performance button and no LCT cooler. Nothing is written to them, and the stock power limits are not known |

What does not need the vendor works on every laptop: monitoring, the overlay, Curve Optimizer, CPU frequency, the GPU tuner, refresh rate, Flydigi coolers, and power limits that a profile sets itself.

To add a vendor:

1. Create `Vendors\OpenChassis.Vendors.<Name>` with its `IVendor` and a `Chassis` per model.
2. Create `Vendors\OpenChassis.Vendors.<Name>.Ec` with its `IEcVendor`, whose `CreateEc` returns an `ILaptopEc`. Implement the interfaces of the capabilities the laptop has; the engine refuses the others' verbs with `NotSupported`. List it in the engine's `Laptop`.

3. Create `Vendors\OpenChassis.Vendors.<Name>.Devices` with its `IDeviceVendor` (`OpenChassis.Platform\Devices`): the devices the app drives itself, because they need no privilege. Implement the members for what the laptop has; the others stay null. List it in `ThisLaptop`.

They are three projects because each process may load only its own: the engine the EC code, the app the devices, and both the facts.

### Controls the vendor does not support

They stay visible, grayed out, with "Not supported on this laptop" as their tooltip. Mark a control with the feature it needs:

```xml
<ui:CardControl controls:Requires.Feature="FanBoost" ... />
```

`Requires` owns the control's `IsEnabled`. If code sets that too, put the mark on a parent. In code, ask `ThisLaptop.Supports(...)`. The app learns the features from `engine.get_info` (`LaptopFeatures`); until the engine has answered, everything counts as supported on a known vendor's laptop.

The stock power limits of a generic laptop are not known, so `ThisLaptop.StockMode` is null there. A preset then leaves the limits it does not set itself to the system.

Still shared, and still Uniwill's: the EC codecs, the register map and the firmware-variable allowlist in `OpenChassis.Core\Ec`.

### Write validation

The engine checks every write before the hardware sees it. No verb writes a register of the caller's choice.

- **Values are validated.** The `OpenChassis.Core` codec validators (`EcDutyCodec.ValidateDutyTable`, `EcTemperatureCodec.ValidateTemperatureSteps`, `EcPowerCodec.ValidatePowerLimit/TccOffset/PerformanceMode/StockMode`, `EcBatteryCodec.ValidateMode`) are called by the `UniwillEc` setters **before** any handshake or register sequence, so a bad preset is refused with `InvalidValue` and the EC keeps its previous bytes — the engine reports, it does not clamp.
- **Firmware variables pass an allowlist.** In `device.set_nvram_value` the caller names the variable, and the pipe admits every interactive user, so `NvramWriteGuard` allows only the `OemMagicVariable` GUID family (`OpenChassis.Core\Ec\NvramWritePolicy.cs`). A refusal is `BadRequest`.

`--gate=report-only` (engine CLI, never set by the installer) logs a refused firmware variable and writes it anyway, for finding out in the field that the allowlist is too strict. Value checks are never skipped.

CPU platform (AMD vs Intel) matters for the GPU-mux byte encodings: the engine takes it from `Machine.Cpu` (the boot processor's vendor identifier in the registry), the app resolves the same fact from `Family.TYPE` (CPUID + WMI) for its own encodings.

Register and table formats are documented in [Uniwill EC fan control](../protocols/uniwill-ec-fan-control.md), [Uniwill EC battery charge control](../protocols/uniwill-ec-battery-control.md) and [NVIDIA GPU power control](../protocols/nvidia-gpu-power-control.md).

The battery rows are read-mostly by evidence: the chassis' charge mode (`0x07A6`, field bits 3-5) is writable through `battery.set_mode` with the codec validator in front; the charge-gate bit (`0x0742!bit4`, multiplexed with the fan-turbo support flag) and the charge thresholds (**derived from the mode**, because the field probe refuted the sibling chassis' threshold registers on this family) surface through read verbs and the Battery page's 5 s poll. A pre-U-103 engine answers the new verbs with `UnsupportedVerb` and the rows hide; nothing writes an address whose semantics this chassis has not demonstrated.

The power-contract truth path (U-107) is the guardian's drift oracle: `power.get_contract_truth` reads the GPU cTGP/DB register set (`0x0743` enable / `0x0744` cTGP / `0x0745` pool / `0x0746` DB, plus `0x0727!bit6` custom-profile) and the CPU PL pair (`0x0783`/`0x0784`) in one serialized power-domain pass. The truth is the EC's own bytes because laptop NVML answers NOT_SUPPORTED for power limits (the app substitutes the default); `power.heal_contract` replays the preset pipeline's own activation sequence (`ActivateGpuPowerControl` / `ApplyCpuPowerLimits`, validators intact) behind per-half flags — deciding **what** to heal is the app's pure policy (`OpenChassis.Core\Supervision\PowerContractPolicy.cs`, whose expected bytes mirror the activation writes, parity pinned on both sides in `PowerContractPolicyTests` + `UniwillEcGpuPowerTruthTests`).

The device-switch verbs (U-108) ride the shared-byte discipline. AC recovery is `0x0726!bit3` — the **same byte** the activation handshake RMWs at bit 7 (and the open-revo registry names bit 7's neighbourhood for the Q-key LED white bit, `MASK_QKEY_WHITE_1830`), so every writer on the address is bit-scoped (`EcSwitchCodec.AcRecoveryByte` returns every other bit unchanged, pinned across all 256 input bytes) and the power-domain queue serializes them; `power.set_ac_recovery` answers with the byte the EC reads back. Fn lock is the plain RMW `0x074E!bit4` (open-revo's `0x11`/`0x01` encoding, field-verified writable here). Win-lock has no state write at all: the truth is the status byte `0x0768!bit0` and the act **fires** `0x0767!bit0` (the trigger byte the lighting effects share, ordered on the keyboard domain), which TOGGLES the lock, self-consumes, and debounces re-fires (lab box 2026-10-31: flip in ~0.1 s, a re-fire seconds after the previous one swallowed). So the engine fires ONLY on truth mismatch — a fire-on-match toggles away from the target — exactly once per command, verifies by re-read, and `keyboard.set_win_lock` reports the **observed** lock state. The state is EC-owned across app restarts, so the Settings rows re-read truth at construction and never re-apply; a pre-U-108 engine answers `UnsupportedVerb` and the rows hide (`docs\acpi\SwitchDiagnostic` / `WinLockProbe` fix the semantics; report: `wiki\runtime-tests\0.9.7-u108-device-switch-probe.md`).

## AMD CPU path (app-side)

The AMD backend loads PawnIO modules from the app's `Assets/AMD/PawnIO` (the `.bin` files stay in the app root where the RyzenSmu loader resolves them) and uses a mailbox abstraction to talk to the Ryzen SMU. `Family.setCpuFamily()` selects the processor family and command mapping. It runs once per process inside `App.PlatformIdentityDetected` (with `ThisLaptop.Detect`); the startup preset restore awaits that task, because it runs in parallel with hardware detection and an Unknown family sends no CPU limits or Curve Optimizer. Profile commands apply sustained/fast power limits, thermal limits, Curve Optimizer offsets and other inherited UXTU operations. The shared Ryzen access layer is deinitialized on shutdown.

## Intel CPU path (app-side)

The Intel backend loads `IntelMSR.bin` and `IntelMCHBAR.bin` through PawnIO and implements power-limit and voltage controls. CPU voltage controls may be unavailable when firmware locks the interface even if the family is recognized.

## NVIDIA GPU path (app-side reads, engine-side writes)

`NvTuning` combines the managed NvAPI wrapper, NVML P/Invoke, private NVAPI calls for V-F curve access, and — for laptop power ceilings and Dynamic Boost coordination — the EC fields, which now travel as `power`-domain RPC verbs. Application order matters: power ceilings affect whether the driver accepts a curve, so custom-profile logic sets power before and after curve changes.

**Reads are app-side, writes are not.** NVAPI's clock and voltage setters are privilege-gated: an `asInvoker` caller is answered `0xFFFFFF77` = `NVAPI_INVALID_USER_PRIVILEGE` and the write never lands (field, 2026-11-10: every V-F curve apply after phase 4 returned it, so presets kept showing offsets the GPU never had — MSI Afterburner applies the same curve because it runs elevated). The V-F curve apply (`0x0733E009` clock-boost table), the core/memory pstate write (`SetPerformanceStates20`) and the DRS preference (`0x8B34C9A2`) therefore travel as `gpu.apply_vf_curve` / `gpu.set_clocks` / `gpu.set_drs_preference` through `OpenChassis.Hardware\Gpu\NvApiGpuTuning.cs`, whose LocalSystem token the driver accepts; the preset pipeline (startup, tray, Adaptive, Automations) and the Presets page reach them through `IGpuTuningCapability`. The pstate write keeps its honesty rule engine-side: a driver that declares `PerformanceStatesInfo.IsReadOnly` is reported as a refusal, never as success. The app's local NVAPI writes stay as the fallback for a machine whose engine is not answering (and are what an elevated dev run uses), and a refusal is logged at Warning naming the privilege answer instead of a bare hex status. Curve *reads* (`TryGetVfCurve`) stay in the app process — they answer unelevated, and the editor polls them live.

Per-operation admin flows (dGPU PnP hotswap, webcam PnP) elevate through `Scripts/Misc\ElevatedProcess` (`runas`, hidden, exit-code verified) rather than running the whole app elevated.

## Lighting and the Performance button (app-side)

`IDeviceVendor` gives the app the two as interfaces, null where the laptop has none:

- `OpenLighting()` opens an `ILaptopLighting`: the keyboard's backlight, its frame stream and the front light bar. Whoever opens it disposes it. `LightingApplier` is the one place that turns saved settings into calls on it; the startup, resume, the plug, the tray, presets and games all go through it, and only the Keyboard and Light Bar pages write their edits themselves.
- `WatchPerformanceButton()` reports presses. `QKeyButtonService` turns them into preset switches.

Uniwill's laptops have an ITE 8291 for the lighting (`Ite8291Lighting`, HID; see [the protocol](../protocols/ite-8291-keyboard-hid-protocol.md)). The button arrives as a WMI event of the EC (`PerformanceButtonWatch`). `Ite8291LightingTests` pins the reports byte for byte. The EC-side keyboard and light bar operations are `keyboard`-domain verbs.

## Flydigi HID devices (app-side)

`FlydigiCoolerHidService` supports the BS2-family USB protocol: enumeration, input-report parsing, fan gear/direct RPM/curve/RGB writes, power and arrival notifications, health checks with reconnect backoff, and settings at `%APPDATA%/OpenChassis/bs2pro_settings.json`. Realtime RPM commands need a keepalive re-send every ≤5 s (firmware leaves realtime mode otherwise).

## Flydigi BS1 BLE (app-side)

`FlydigiCoolerBleService` uses WinRT enumeration and GATT: discovery, characteristic discovery, session state, heartbeat writes (~2.5 s, the device expects traffic near every 3 s), notification parsing, OS arrival/removal monitoring. Settings: `%APPDATA%/OpenChassis/bs1_settings.json`.

## Hydro UI / LCT BLE (app-side)

| Part | Where | Has |
| --- | --- | --- |
| Driver | `LctCooler` in `OpenChassis.Vendors.Uniwill.Devices\Lct`, behind `ILaptopCooler` | The Bluetooth link (Nordic UART over GATT) and bringing it back, the commands (`LctProtocol`), flow meter and firmware version |
| Service | `HydroUIService` in the app | What the user set, putting it back after a reconnect, Smart Mode, standby. The config document `hydro-ui` in `openchassis.db` |

`IDeviceVendor.CreateCooler` gives the service the driver, or null on a laptop whose vendor has no cooler; then nothing ever connects. The driver asks its owner (`ILaptopCoolerOwner`) for the last cooler's address and whether to connect on its own.

**How OCW gets the cooler link back.** A connected BLE peripheral stops advertising, so waiting for advertisements alone misses a cooler whose link Windows already holds. Three paths, all event-driven:

| Cooler state | Seen by | Action |
| --- | --- | --- |
| Advertising (link down) | Pending-device watcher (`BluetoothLEAdvertisementWatcher`) | Connect, with a 30 s cooldown after a failed try. |
| Link up in Windows, no OCW session | `CoolerLinkWatch` (`BluetoothLEDevice.ConnectionStatusChanged` for the saved address) | Attach to the held link: up to 3 tries per link-up episode, the next one 5 s after a failed connect; the count resets when the link drops. |
| Session dropped (`GattSession` Closed) | `OnGattSessionStatusChanged` | `DisconnectAsync`, then the bounded reconnect loop plus both watchers. |

Rules that keep a connect from stranding the link (field case 2026-12-10, below):

- **Every GATT step has a deadline** (`BleStep`): 10 s per step, 20 s for service discovery, 3 s per teardown write. A result that arrives after its deadline is disposed.
- **A failed connect releases everything it opened**, the last retry included: the GATT service handles it opened (an open handle keeps the radio link up), `MaintainConnection` set back to false, then the session and the device.
- **One connect at a time** (`_connectGate`). A caller that waited and finds the same cooler connected returns true without reconnecting.
- **`DisconnectAsync` always re-arms**: its in-progress flag is cleared in a `finally`, and a throwing `ConnectionChanged` subscriber cannot skip the reconnect start.

Field case (2026-12-10, before this fix): six times in two days, after an OCW relaunch, Windows reported the cooler's link up while OCW held no session (EC flag 0x07C7 bit 1 clear for more than 120 s), and OCW logged no connect failure at all. Killing that OCW dropped the link at once, so the stuck process itself held it: a connect step that never returned kept the session open, and the cooler, being connected, never advertised for the watcher. The retired `uniwill-lpp-listener` worked around it by closing OCW and restarting Bluetooth; OCW now recovers by itself.

## Hardware monitoring (app-side)

`HardwareMonitoringService` exposes category leases over LibreHardwareMonitor; Dashboard holds a persistent CPU/GPU/memory/battery lease, temporary consumers get `IDisposable` leases.

`EcTelemetryService` is the EC-telemetry counterpart: it polls fan duty, temperatures and RPM through `IEcTelemetryCapability` (the `telemetry` queue keeps these fast reads unblocked behind writes in other domains) and feeds the tray, overlay and dashboard. A fan RPM that is 0 or implausible counts as not reported: the CPU and GPU cards then show the percentage alone, and the overlay has no RPM row.

The overlay's extra metrics have three sources. GPU memory temperature (in the VRAM row) and limit reason come with the fast sensor group: the reason is NVML's clocks event reasons (`NvTuning.ReadLimits`, `GpuLimits`), read under the same guard as the rest of the GPU row. GPU voltage is NVAPI's current core voltage (`NvTuning.ReadCoreVoltage`), read there too. CPU VRM temperature, CPU voltage (the VDDCR_VDD rail, not the per-core VIDs), CPU current (TDC and EDC), GPU hotspot and GPU input current come from HWiNFO64's shared memory (`HwInfoReader`): LibreHardwareMonitor has the hotspot only for an administrator, which the app is not. The input current is its board input power divided by the voltage. The active preset is the title bar's. A metric without a reading gets no row (`RtssOsdFormatter`).

The GPU card's Power State row is NVML's P-state (`NvTuning.ReadPowerState`), P8 to P0. It is hidden while the AMD GPU is the active one: AMD's driver reports no such state.

The battery card's energy, rate and time come from Windows' power manager (`CallNtPowerInformation`, `SystemBatteryState`), in the battery's own mWh and mW. `DashboardViewModel` evens the rate out over about ten readings, and the time counts to the charge limit while charging, to empty while discharging (`BatteryEnergy`).

The disk cards read each internal drive with Windows' storage queries (`DiskMonitor`, `StorageQuery`): the NVMe health log for temperature, wear and totals, and the disk performance counters for the load. Both work on a handle without access rights, so no elevation and no LibreHardwareMonitor, whose storage sensors stay off. Health is 100 minus the drive's own *percentage used*. A drive that is not NVMe shows its load only.

**CPU temperature has two sources, and which one answers is a privilege question.** The CPU's own sensor (LHM's MSR-derived "Core Average"/"CPU Package") needs the PawnIO driver, and PawnIO's device ACL is System + Administrators (its INF ships `D:P(A;;GA;;;SY)(A;;GA;;;BA)`), so an asInvoker process - the app in a per-machine install - gets access denied and no CPU sensor at all. The fallback is the EC's own reading (register `0x043E`, the sensor the EC fan curve runs on), which reaches the app over `telemetry.get_cpu_temperature` with no privilege: the LocalSystem engine opens `\\.\ACPIDriver`, and the pipe DACL admits the interactive user.

`HardwareMonitoringService.ApplyCpuTemperatureSource` applies the precedence: the CPU sensor wins when it answered, the EC replaces it when it did not, and both absent leaves `0` with source `None`, which the UI renders as `--`. The source is recorded on the snapshot (`CpuTemperatureSource`) and the dashboard card's tooltip names it, because the two sensors are not the same number - the EC reading is quantized and follows the EC's own polling - so a fallback must never be silent. Consumers of the snapshot (dashboard, tray widget, overlay, Flydigi smart-fan temperature input) all receive the fallback through that one seam; `ReadSensor` consumers (Adaptive mode's per-sensor reads) see only the LHM tree and have no EC fallback.

## FPS monitoring

`FpsMonitoringService` prefers RTSS shared memory, falls back to ETW DXGI/D3D present events, and yields no FPS for protected/unrecognized processes; process metadata is cached because enumeration can be expensive or denied.

## Display and MiniLED

Refresh-rate selection uses Win32 display configuration APIs; MiniLED dimming uses the OEM WMI class/methods with write verification; panel identity is cached at startup.

## Common adapter behavior

- Unsupported or missing devices hide/disable feature surfaces; discovery failures log or raise status events.
- An engine that is stopped, crashed mid-call, or missing answers `EngineException` with a stable code (`HardwareUnavailable`, `Timeout`, `Busy`, `InvalidValue`, `HardwareFault`); pages degrade per feature.
- Reconnect-capable services back off or wait for device-arrival events; resume treats BLE/HID sessions as stale and rebuilds them.
- Persistence loads defaults when a settings file is absent or unreadable.

Wire formats live under [`wiki/protocols`](../protocols/device-communication-protocols.md).

[Back to documentation index](../README.md)
