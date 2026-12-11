# Uniwill EC Battery Charge Control

Register-level notes for the EC battery charge-control family, field-verified on the lab
box 2026-10-30 with the read-only probe `docs\acpi\BatteryDiagnostic` (report:
[Battery Charge-Control Field Probe](../runtime-tests/0.9.4.2-u103-battery-charge-control-probe.md)).
The engine owns these registers; the app reaches them only through the `battery` verbs.

## Charge mode — `0x07A6` (write + read)

The register carries a **mode field plus other firmware-owned bits**. Two chassis families
encode the mode at **different bits**, and the two claims collide at bit 3:

| Family | Mode encoding | Bit 3 means |
|---|---|---|
| **UCU / MechControl IDY_7Y** (this product's chassis) | field at bits 3-5 (`mask 0x38`): `0x08` = High Capacity (100 %), `0x18` = Balanced (80 %), `0x28` = Stationary (60 %) | part of the mode field |
| **OpenRevo registry chassis** (`ec_registry.json`) | mode bytes `0x01` LONGLIFE / `0x11` BALANCE / `0x21` STATION, written read-modify-write preserving `TOUCHPAD_BITMASK 0x08` | touchpad state |

Lab evidence: `0x07A6 = 0x28` decodes cleanly as Stationary in the UCU family and matches
no OpenRevo mode byte. `UCU.Core\Ec\EcBatteryCodec.cs` implements the UCU family:
`EncodeMode` writes the field literal (the OEM tool's literal write, not read-modify-write),
`DecodeMode` masks the field and falls back to High Capacity on an unrecognised value so
the UI always shows a mode. The collision is why nothing from the sibling family is
written on this chassis.

## Charge thresholds — **no registers on this family** (derived view)

The OpenRevo registry exposes `ADDR_BATTERY_LIMIT_UP = 0x07C9` and
`ADDR_BATTERY_LIMIT_DOWN = 0x07D0` (percent; its driver writes `limit` and `limit-5`, and
reads up masked `& 0x7F`). On the lab box those bytes read **`0x07C9 = 0`, `0x07D0 = 95`** —
not a percent pair, failing the registry's own `60..100 / down<up` sanity contract. They are
**not** thresholds here, and UCU writes neither address (the constants exist in `EcEngine`
for the next probe, with no write path).

What this chassis does expose is the mode's capacity ceiling, so the threshold pair the UI
shows is **derived** (read-only) in `EcBatteryCodec`:

- `Up` = the mode's ceiling (100 / 80 / 60 %),
- `Down` = `Up - 5` (the OpenRevo driver's hysteresis convention; pair floor `55 %`),
- `ValidateThresholds(up, down)` pins the contract: up in `60..100`, down in `55..100`,
  down strictly below up. Every derived pair satisfies it by construction.

The HYDROC-16 G2 (project id `0x1A`, read-only probe 2026-12-10) agrees: `0x07C9` and
`0x07D0` both read `0`. The mainline Linux `uniwill-laptop` driver has the same split: a
percent end-threshold at `0x07B9` only on the models it lists for it, and the `0x07A6`
profile on the rest. Neither has a way to discharge on AC.

## Limits between the modes — engine-held

Any limit on the 5 % grid from 60 to 100 is held by switching between the two modes around
it (`UCU.Core\Ec\ChargeLimitPolicy`): the mode above it charges, the mode below it holds.
Above its ceiling a mode only stops charging; it does not drain the battery: the G2 kept 100 %
for 22 h on the 80 % mode, with the charger powering the laptop (Windows: on AC, neither
charging nor discharging). So at the limit the charge stays where it is.

- **At or above the limit:** the hold mode. **At or below `limit - hysteresis`:** the charge
  mode. **In between:** the current mode stays, which is the hysteresis (2, 3, 5, 8 or 10 points,
  default 5).
- **60, 80 and 100 %** are simply their mode; they restart charging where the firmware does,
  so the hysteresis does not apply to them.
- **Who runs it:** `UCU.Engine\Charging`, from boot and without the app, on power events
  and never on a timer. `PowerNotifications` registers power-manager callbacks (they work in a
  windowless service): `GUID_BATTERY_PERCENTAGE_REMAINING` (each 1 %),
  `GUID_ACDC_POWER_SOURCE` (plug, unplug) and resume wake `ChargeLimitService` to re-check,
  so the limit lands on its percent. Suspend and service stop park the hold mode, because
  nothing watches the battery then: a battery below the hold mode's ceiling charges only to
  that ceiling while asleep or off. A charging-mode write from outside UCU (the OEM tool, a
  raw register write) stands until the next event.
- **Where the limit lives:** `charge-limit.json` beside the engine log
  (`%ProgramData%\UCU\engine`), sent by `battery.set_charge_limit`; the app keeps its copy in
  `ChargeLimitPercent` / `ChargeRestartDelta` (an unset percent comes from the old
  `BatteryMode`) and sends it again at startup and after a resume.
- A direct `battery.set_mode` (an app from before this) clears the held limit, so the two
  never fight.

## Charge gate — `0x0742` bit 4 (read-only)

Bit 4 (`0x10`) marks an active charge gate: charging is held at the ceiling. The same
register/bit is `FAN_TURBO_SUPPORTED` on the fan rows — the EC byte is
**feature-multiplexed**, so each row reads its own bit's meaning and never the other's.
The lab box idles at `0x02` with the battery at 99 % on AC (bit 4 clear).
`EcBatteryCodec.IsChargeGateActive` masks the bit; the Battery page renders it live on the
existing 5 s poll (`battery.get_gate_status`).

## Platform override — `0x0770` (read-only)

`0xFF` is the documented **reset** value — the lab box idles there, and the 0x0770-0x077F
scan reads all `FF` (a `55 AA` marker sits at `0x077E/0x077F`; semantics not claimed).
The pin value is `5` (legacy builds also wrote `4`); **any** value other than `0xFF` means
an override is in effect, i.e. the EC applies charge modes non-naively because a
firmware-side or third-party tool spoofed the platform. `battery.get_platform_override`
surfaces it and the Battery page shows the notice row only while it is set. UCU never
writes this register.

## Power source — `0x0490` and `0x07CC`

Bit 0 of `0x0490` is AC (any charger). Which charger comes from the low bits of `0x07CC`,
probe evidence from one HYDROC-16 G2 on 2026-12-10 (five plug runs, not in any driver):

| State | `0x0490` | `0x07CC` |
|---|---|---|
| Battery | `0x0E` | `0x80` (`0x90` while a USB-C charger negotiates) |
| Barrel adapter | `0x07` / `0x0F` | `0x81` |
| Barrel adapter + USB-C | `0x0F` | `0x91` (the adapter powers the machine) |
| USB-C alone | `0x0F` | `0x92` |

Bit 0 = barrel adapter in, bit 1 = USB-C supplying, bit 4 = USB-C attached. Bit 7 is the
USB-C power priority the Linux `uniwill-laptop` driver documents (set = performance,
clear = charging). `EcPowerSourceCodec` reads USB-C only when bit 1 is set without bit 0,
so a model without these bits reads as AC, as before. The other `0x0490` bits changed
with charge state, not the charger, and are not read.

A brick-to-USB-C swap is not clean: the line reads battery for about 4 s while the USB-C
contract settles, and `0x07CC` flickers between `0x92` and `0x80` meanwhile.

The 140 W USB-C charger cannot carry the AC presets. On 2026-12-10/11 the HYDROC-16 G2
hard-reset four times (Kernel-Power 41, no bugcheck), each time on USB-C power with the EC
in an AC preset's performance mode (CPU 125/150 W). Three times the laptop died 3–10 s
after UCU applied that mode as USB-C came online. Once, the brick was pulled while the
mode was already active. At 22:57 the USB-C supply dropped (`0x92` → `0x80`) a second
before the reset. The USB-C preset therefore defaults to Office (Default). Pulling the
brick while USB-C is attached is still unsafe under a performance preset, because the
EC raises no event when USB-C is added next to the brick.

Bit 7 is the only bit UCU writes, read-modify-write under the EC lock and only when it
differs (`EcEngine.SetUsbCPerformancePriority`). The app writes it only once the owner picks
a priority on the Battery page, then again at startup, after a resume and after every EC
charger event. Both Linux drivers restore it on resume, and TUXEDO's also restores it on
the adapter-change event (`0xAB`). The firmware's own value read `1` (performance) on this
machine in every state.

## Capability surface

`battery.set_charge_limit` (any 5 % limit, above), `battery.get_mode` / `battery.set_mode`
(the firmware modes alone), `battery.get_power_source` and `battery.get_usb_c_performance_priority` /
`battery.set_usb_c_performance_priority` (above), plus the U-103
read-only verbs `battery.get_gate_status`, `battery.get_thresholds` (the held limit's own
pair when one is held),
`battery.get_platform_override`. An engine predating them answers `UnsupportedVerb`, and
the app hides the status rows; EC-absent machines keep the page's unavailable card.
Refusals: a mode outside 0-2 is `InvalidValue` (the codec validator) with the register
untouched.
