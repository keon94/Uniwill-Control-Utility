# Supported Hardware and Features

## Evidence levels

The repository does not contain an executable hardware test matrix. Documentation therefore distinguishes only facts visible in code:

| Level | Meaning |
| --- | --- |
| Enumerated | A detector has an explicit manufacturer/model, USB ID, BLE name, panel ID, or chassis rule. |
| Parameterized | A SKU/configuration record supplies model-specific values selected by runtime matching. |
| Implemented | A transport and command path exists in code. This does not prove operation on every enumerated device/firmware. |

No stronger claim is made without external run evidence. EC layouts, WMI instance names, firmware behavior, USB identifiers, and power limits may vary between visually similar systems.

## Laptop models

`Vendors/UCU.Vendors.Uniwill` holds one `Chassis` definition per model: how to recognise it, its stock power limits, its picture and its driver page.

- Eluktronics HYDROC-16 G2, by its model name.
- XMG NEO 16: A25 (baseboard `X6FR`), E25 (`X6AR`) and M26 (`XxAF`).
- PCSpecialist Recoil III 16, AMD and Intel.
- Mifcom 16, AMD and Intel.
- Tuxedo Stellaris 16 Gen7, AMD and Intel.
- Mechrevo Dragon 16 Ultra (`X6FR`) and Aurora 16 Ultra (`X6AR`).

Except for the HYDROC-16, a model is recognised by its maker and the mark in its baseboard name. An unlisted laptop with Uniwill's controller shows its own model name and gets the same limits and features as the listed ones, because another brand may sell the same design.

A laptop without that controller is a generic one. UCU writes nothing to its EC, and grays out the options that need the maker's support: fan curves and Fan Turbo, GPU display mode, battery charge mode, keyboard and light bar, the liquid cooler and the keyboard locks. See [Vendors](../architecture/hardware-integration.md#vendors).

To add a model, put its definition in `Models/` and list it in `UniwillVendor.Models`.

The power limits depend on the CPU vendor and the GPU (see [Stock power limits](../architecture/preset-and-adaptive-pipelines.md#stock-power-limits)). A model that ships with others gets its own `PowerTable`.

## Panel identities present in code

The panel database enumerates two MiniLED identities (`BOE0D5A` / `NE160QDM-NM9` and `AUO30A5` / `B160QAN03.K`) plus multiple IPS model strings. Local-dimming UI exposure depends on a WMI monitor matching one of the MiniLED entries.

## Processor and GPU paths

| Area | Mechanism | Notes |
| --- | --- | --- |
| AMD CPU | PawnIO modules + SMU mailbox commands | Family detection selects command behavior and supported controls. |
| Intel CPU | PawnIO MSR/MCHBAR modules | Includes PL1/PL2 and optional voltage paths. |
| NVIDIA GPU | NvAPI wrapper, NVML P/Invoke, private NVAPI calls, Uniwill EC | Used for power, Dynamic Boost, clocks, inventory, MUX state, and V-F curves. |
| AMD display/GPU helpers | Bundled ADLX DLLs | Present as runtime payload; the current primary profile pipeline is CPU/EC/NVIDIA oriented. |

## Peripheral paths

| Device family | Transport | Implemented behavior |
| --- | --- | --- |
| ITE 8291 keyboard | USB HID | Global effects, brightness, direction, touch-reactive modes, per-key colors, idle behavior. |
| Uniwill light bar | EC | Power, color, brightness, effect, speed. |
| Flydigi BS1 | Bluetooth LE/GATT | Discovery, connection, gear/RPM control, heartbeat, smart control. |
| Flydigi BS2/BS2 Pro/BS3/BS3 Pro | USB HID | Gear/RPM/curve control, RGB, device settings, reconnect and health monitoring. |
| LCT/XMG Hydro UI | Bluetooth LE/GATT | The page is exposed when the baseboard product contains `X6FR` or `X6AR`; service code implements pump, fan, RGB, status, smart mode, reconnect, standby, and fill cycle. |
| MiniLED panel | OEM WMI method | Local dimming toggle and verification. |

## Feature ownership map

```mermaid
flowchart TB
    Dashboard --> Monitoring[HardwareMonitoringService]
    Presets --> PPA[PresetProfileApplier]
    Adaptive --> DA[DeviceApplier]
    Automations --> PPA
    FanPage[Fan Control] --> EC[UniwillECService]
    KeyboardPage[Keyboard] --> KBD[KeyboardHidService]
    FlydigiPage[Flydigi Cooler] --> FHID[FlydigiCoolerHidService]
    FlydigiPage --> FBLE[FlydigiCoolerBleService]
    HydroPage[Hydro UI] --> WC[WaterCoolerService]
    Overlay --> Monitoring
    Overlay --> FPS[FpsMonitoringService]
    Overlay --> SHORT[ShortcutService]
    Automations --> SHORT
    Settings --> OEM[OemTakeoverService]
    About --> DIAG[DiagnosticsExportService]
    OEM --> ENGINE[Engine oem.* verbs]
    Display --> ICC[ICC profiles + brightness]
```

## Implementation gaps visible in code

- Light-bar state contains a single RGB triplet; there is no per-zone or multi-color light-bar model/transport path.
- The overlay has implemented settings, window, hardware leases, RTSS input and ETW fallback; no automated or repository-recorded runtime validation accompanies it.
- One processor-family path explicitly states that memory timing retrieval is not implemented.
- Hardware enumerations and protocol implementations are broader than the repository's machine-verifiable evidence; support claims require a maintained external run matrix.

[Back to documentation index](../README.md)
