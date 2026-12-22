# Configuration and Data

## Storage overview

UCU persists state in four locations:

```mermaid
flowchart TB
    App[UCU]
    App --> Db[%APPDATA%/UCU/ucu.db]
    App --> Roaming[%APPDATA%/UCU]
    App --> Local[%LOCALAPPDATA%/UCU]
    App --> Install[Application directory]

    Db --> Prefs[Preferences, games, profiles, device settings]
    Roaming --> Devices[Nothing but ucu.db]
    Local --> Curves[Takeover journal, ICC profiles, logs]
    Install --> Legacy[Legacy presets]
```

The config database holds all of the app's settings; the folders keep files that are not settings (a journal, imported ICC profiles, logs).

## Config database (`ucu.db`)

`%APPDATA%\UCU\ucu.db` is a SQLite file behind `UCU.Storage.IConfigStore`, the data access layer: business code uses the interface, only `SqliteConfigStore` knows SQLite. It holds one table of (section, key, value), values in each caller's own text form. Every call is one transaction; `Update` takes the write lock before it reads, so a read-modify-write never interleaves with another. WAL journaling lets reads run beside a write. The app opens it through `ConfigDatabase.Store`; the `UCU_CONFIG_DB` environment variable points it at another file (the test project and the page harnesses do, so they never touch the user's settings).

| Section | Owner | Rows |
| --- | --- | --- |
| `settings` | `StoreSettingsProvider` | One per app setting (see below). |
| `adaptive-games` | `AdaptivePresetManager` | One per game: its name, and Adaptive Mode's settings for it (base preset, overrides and their values) as JSON. Saving or deleting a game writes only its row. |
| `adaptive-custom-apps` | `AdaptiveCustomApps` | One per game or app added with Browse: its name, and its path and whether that is a folder. |
| `adaptive-removed-games` | `AdaptiveRemovedGames` | One per discovered game the user removed from Adaptive Mode (the name; no value). |
| `documents` | `ConfigDocument` | One per device page's settings, keyed by name, holding the owner's own JSON (see below). Read and written whole; text that no longer reads is set aside as `<name>.unreadable`. |
| `power-profiles` | `PowerProfileStore` | One per custom power profile, keyed by its id: its place in the list and the profile (category, name, `Air` and `Water` settings, each may name a fan curve in `FanCurveProfile`, `Water` also a pump curve in `CoolingCurveProfile`; the keyboard and light bar it sets, null when none). A save replaces the section in one transaction. The read-only Default profiles are not stored. |

| Document | Owner | Content |
| --- | --- | --- |
| `fan-control` | `FanControlSettingsService` | Two fan profiles, each with unified/split EC curves, thresholds and smart-fan configuration: Air at the top level, Water in a `"Water"` object. Each has its own named curves in `CustomCurves` (name and 11 zone duties); `UnifiedPreset`, `CpuPreset` and `GpuPreset` name one of them or a read-only default (Silent, Balanced, Performance, Full Speed, Off). A save rewrites its cooling's profile under the write lock (`ConfigDocument.Update`). |
| `keyboard` | `KeyboardSettingsService` | Keyboard power, brightness, effect, colors, per-key data, idle behavior. |
| `keyboard-before-game` | `KeyboardSettingsService` | The user's keyboard state while an Adaptive game overrides it, to restore it across a restart. |
| `flydigi-bs2pro` | `FlydigiCoolerHidService` | HID cooler fan/RGB/device/curve settings. |
| `flydigi-bs1` | `FlydigiCoolerBleService` | BLE cooler settings. |
| `hydro-ui` | `HydroUIService` | Hydro UI connection, pump/fan/RGB/smart-mode state, including the Smart Mode curve (`smartModeCurve`: fan % and pump voltage every 5 °C from 30 to 100 °C), `smartModeHysteresis` (°C) and `smartModeDwellSeconds`. The user's own curves are in `smartModeCurveProfiles`, and `smartModeCurveProfile` names the running one ("Default" is read-only, `HydroSmartCurve.CreateDefault`); `smartModeCurve` stays a copy of it for older builds. |
| `overlay` | `OverlaySettingsStore` | Overlay visibility, metrics, refresh, scale, opacity, placement and hotkeys. |
| `power-contract` | `PowerContractStore` | The power contract the last preset apply established (U-107); unreadable means no contract. |
| `vf-presets` | `VfCurvePresetStore` | V-F curve preset slots. |
| `vf-stock` | `VfStockCurveStore` | Captured stock V-F points. |
| `watchers` | `WatcherStore` | Watcher hub rules (U-201); the record is the document. |
| `shortcuts` | `ShortcutStore` | User shortcut map (U-204): chord -> vetted action. The store sanitises on load (unparseable chord, duplicate chord first-wins, missing payload, 32-row cap). |

On startup `JsonFileImport` moves the files earlier builds kept for these (`fancontrol_settings.json`, `keyboard_settings.json`, `keyboard_saved_settings.json`, `bs2pro_settings.json`, `bs1_settings.json`, `watercooler_settings.json` in `%APPDATA%\UCU`; `overlay.json`, `power_contract.json`, `vf_presets.json`, `vf_stock.json`, `watchers.json`, `shortcuts.json` in `%LOCALAPPDATA%\UCU`) into their documents, once, while a document is absent, as they are, and logs each move. The files stay where they are.

## .NET user settings

`Properties/Settings.settings` defines user-scoped settings. They live in the config database, section `settings`, one row per setting in its usual string form (`StoreSettingsProvider`, the provider `Properties/Settings.cs` names). `Settings.Default.Save()` writes only the settings changed since the last save, so two parts of the app saving different settings never undo each other. A setting with no row has its default.

Major setting groups include:

- Startup: start on boot, delay, start minimized, minimize-on-close.
- Profile state: active built-in/custom profile, command strings, custom CPU/GPU values.
- Automations: AC, DC, resume profile and command fields.
- Adaptive state: running flag, automatic start/switch, per-domain enable flags.
- Application: language, update checks, prerequisite dialog, logging level.
- Lighting/battery: light-bar values and battery mode.
- Feature gates: Flydigi, GPU power boost, GPU clocks, local dimming.


## `%LOCALAPPDATA%/UCU`

| File | Owner | Content |
| --- | --- | --- |

| `oem-takeover-journal.json` | `Services/OemTakeoverService` | User-scope takeover journal (U-203): HKCU Run renames, UWP AppModel `State`, StartupApproved flag bytes - "mutations not yet undone". Merged with the engine journal for the UI. |
| `icc/` | `Scripts/Misc/Display` | Imported ICC profiles (U-205), validated before they land here and offered next to Windows' own set. Per-user because the spool folder needs administrator rights. |
| `logs/ucu_log<yyyyMMdd>.txt` | `App` (Serilog file sink) | Structured diagnostic log; daily rolling, 8 MiB per file. Written per user because a per-machine install cannot write its own directory; an unwritable folder degrades logging to the console rather than failing startup. The **Logs** page (footer, below Settings) shows the same entries live: `Services/LogStream` is a third Serilog sink that keeps this session's last 5,000 entries in memory and pushes new ones to the page. The page has search and Ctrl+C copy, and it never reads the file. |



## `%ProgramData%/UCU` (engine service)

| File | Owner | Content |
| --- | --- | --- |
| `engine/engine<yyyyMMdd>.log` | Engine (Serilog) | Service-side log: EC init/handshake, dispatcher faults, `[Oem]` pause/resume action lines, RTSS/session routes. Written as LocalSystem because a support case may exist on a machine where the user never started the app. |
| `engine/oem-takeover-journal.json` | `UCU.Hardware/Takeover/OemTakeoverService` | Machine-scope takeover journal (U-203): HKLM Run renames, service start-type parkings (with the `|running` flag), task disables - the reversible record the restore consumes. |

## Application directory

The executable directory is stored in `Settings.Default.Path`. Current/legacy files include:

| File | Status |
| --- | --- |
| `apuPresets.json` | Legacy custom AMD APU store retained by backup/import. |
| `amdDtCpuPresets.json` | Legacy custom AMD desktop store retained by backup/import. |
| `intelPresets.json` | Legacy custom Intel store retained by backup/import. |
| `bs2pro_settings.json` | Legacy/application-directory preset data included in backup/import. |

Adaptive presets used to resolve through `Settings.Default.Path` too; they live in `%APPDATA%/UCU` now, so an update replacing the version folder cannot take them, and a per-machine (MSI) install, run unelevated from Program Files, can still write them. The engine service is what makes the per-machine install viable: the privileged EC work moved out of the app.

## Packaged read-only data

- `SkuData/skus.json` is copied beside the application and resolves model-specific profile values.
- `Localization/*.json` files are embedded resources.
- Assets contain images plus native modules and helper binaries selected by the project file.

## Backup format

`PresetBackupService` writes version `2` JSON. The export includes:

- Legacy processor preset files.
- Adaptive profiles, read from and restored into the config database.
- Flydigi preset data.
- Power profiles; a backup made before them restores none, and the stored profiles stay. Restoring replaces the stored profiles with the backup's; Adaptive games in the backup overwrite the stored game of the same name.
- V-F presets and stock curve.
- Overlay, fan, keyboard, Flydigi, and watercooler settings.
- Most user-scoped .NET settings.

Runtime-only settings such as `FirstBoot`, migration flags, and transient tracking flags are intentionally excluded.

Import validates the top-level shape, accepts legacy version `1`, prepares data before writing, and uses temporary-file replacement. Legacy preset-file writes are rolled back if the grouped operation fails. Other grouped locations are written after preparation but do not share one cross-location transaction.

## Data migration rules

| Migration | Rule |
| --- | --- |
| .NET settings | Framework `Upgrade()` once per application version. |

| Watercooler | Legacy Smart Pump fields migrate only when current Smart Mode fields remain defaults. A curve from before the named profiles becomes the profile "Custom", unless it equals Default. |
| Fan Control | The single Custom slot (`UnifiedDuties`, `CpuDuties`, `GpuDuties`) becomes the named curves "Custom", "Custom 2", ... on load; the old keys go with the next save. |
| Watercooler curve | A file without `smartModeCurve` gets one built from the low/high thresholds and idle/boost speeds (an even ramp through the intermediate fan/pump values), and `smartModeHysteresis` resets to 5 °C because the stored value was never applied before. The threshold fields stay in the file so older builds still read it. |
| Backup | Version 1 merges legacy custom/adaptive objects; version 2 restores the broader state set. |

## Configuration change checklist

When adding a durable setting:

1. Choose the owner and storage location deliberately.
2. Provide a default that preserves behavior for missing JSON properties.
3. Define migration from every previous representation that could still exist.
4. Add the field to backup/export when users would expect it to move machines.
5. Decide whether startup, resume, reconnect, and Adaptive override restoration use it.
6. Add round-trip and migration tests.
7. Update this page.

[Back to documentation index](../README.md)
