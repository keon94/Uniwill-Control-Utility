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
| **OCW / MechControl IDY_7Y** (this product's chassis) | field at bits 3-5 (`mask 0x38`): `0x08` = High Capacity (100 %), `0x18` = Balanced (80 %), `0x28` = Stationary (60 %) | part of the mode field |
| **OpenRevo registry chassis** (`ec_registry.json`) | mode bytes `0x01` LONGLIFE / `0x11` BALANCE / `0x21` STATION, written read-modify-write preserving `TOUCHPAD_BITMASK 0x08` | touchpad state |

Lab evidence: `0x07A6 = 0x28` decodes cleanly as Stationary in the OCW family and matches
no OpenRevo mode byte. `OpenChassis.Core\Ec\EcBatteryCodec.cs` implements the OCW family:
`EncodeMode` writes the field literal (the OEM tool's literal write, not read-modify-write),
`DecodeMode` masks the field and falls back to High Capacity on an unrecognised value so
the UI always shows a mode. The collision is why nothing from the sibling family is
written on this chassis.

### Only the firmware's three ceilings are offered

The Battery page offers 100 / 80 / 60 % and nothing in between. A 60–100 % limit in 5 % steps (#33, #34) is gone, removed 2026-12-14. It held a limit between two ceilings by switching to the lower mode once the charge reached the limit. Field test on a HYDROC-16 G2, on the charger:

- At 90 % the engine set the 80 % mode. The register read back `0x18` and stayed set, but the battery kept charging at ~31 W, to 92 %.
- After an unplug and replug, charging started again at 90 % with the mode still set.
- The 60 % mode (`0x28`), set at 91 %, did not stop it either.

A mode therefore does not stop a charge that is already above its ceiling, so no limit between two ceilings can be held with these modes. The firmware also reverts the register to High Capacity across boots: seen at each engine start, and once within seconds of a write. The app re-applies the saved mode at startup and on resume.

## Charge thresholds — **no registers on this family** (derived view)

The OpenRevo registry exposes `ADDR_BATTERY_LIMIT_UP = 0x07C9` and
`ADDR_BATTERY_LIMIT_DOWN = 0x07D0` (percent; its driver writes `limit` and `limit-5`, and
reads up masked `& 0x7F`). On the lab box those bytes read **`0x07C9 = 0`, `0x07D0 = 95`** —
not a percent pair, failing the registry's own `60..100 / down<up` sanity contract. They are
**not** thresholds here, and OCW writes neither address (the constants exist in `EcVault`
for the next probe, with no write path).

What this chassis does expose is the mode's capacity ceiling, so the threshold pair the UI
shows is **derived** (read-only) in `EcBatteryCodec`:

- `Up` = the mode's ceiling (100 / 80 / 60 %),
- `Down` = `Up - 5` (the OpenRevo driver's hysteresis convention; pair floor `55 %`),
- `ValidateThresholds(up, down)` pins the contract: up in `60..100`, down in `55..100`,
  down strictly below up. Every derived pair satisfies it by construction.

## Charge gate — `0x0742` bit 4 (read-only)

Bit 4 (`0x10`) marks an active charge gate: charging is held at the ceiling. The same
register/bit is `FAN_TURBO_SUPPORTED` on the fan rows — the EC byte is
**feature-multiplexed**, so each row reads its own bit's meaning and never the other's.
The lab box idles at `0x02` with the battery at 99 % on AC (bit 4 clear).
`EcBatteryCodec.IsChargeGateActive` masks the bit; the Battery page renders it live on the
existing 5 s poll (`battery.get_gate_status`).

## `0x0770` — not a platform override

The OpenRevo registry calls this byte a platform override, with `0xFF` as its reset value. Do not
show it as one: the Linux driver names the address `EC_ADDR_ROMID_START` (the ROM and variant ID
block), and a clean X6FR5xxY reads `0x0C`, so "not `0xFF`" says nothing. The Battery page's notice
was removed on 2026-11-11 after it appeared on a machine running only OpenChassis. OCW neither reads nor
writes the register.

## Power source and USB-C

Bit 0 of `0x0490` is AC (any charger); the other bits changed with charge state, not the
charger. OCW takes the line from Windows and treats every charger as AC: it does not tell
USB-C from the barrel adapter. (#47–#54 did, from the low bits of `0x07CC`; they were removed
because the feature went unused. The probe notes stay in those PRs.)

The 140 W USB-C charger cannot carry the AC presets. On 2026-12-10/11 the HYDROC-16 G2
hard-reset four times (Kernel-Power 41, no bugcheck), each time on USB-C power with the EC
in an AC preset's performance mode (CPU 125/150 W). Run on the barrel adapter, or keep the
plugged-in preset conservative while on USB-C.

## Capability surface

`battery.get_mode` / `battery.set_mode` (the legacy 100/80/60 path), plus the U-103
read-only verbs `battery.get_gate_status` and `battery.get_thresholds`. An engine predating them answers `UnsupportedVerb`, and
the app hides the status rows; EC-absent machines keep the page's unavailable card.
Refusals: a mode outside 0-2 is `InvalidValue` (the codec validator) with the register
untouched.
