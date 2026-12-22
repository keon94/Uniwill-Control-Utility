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

    Db --> Prefs[General preferences and active state]
    Roaming --> Devices[Fan, keyboard, Flydigi, Hydro settings]
    Local --> Curves[Custom presets, V-F data, overlay, logs]
    Install --> Legacy[Legacy presets]
```

This split reflects incremental development. The JSON stores are moving into the config database one group at a time; backup/import bridges the rest.

## Config database (`ucu.db`)

`%APPDATA%\UCU\ucu.db` is a SQLite file behind `UCU.Storage.IConfigStore`, the data access layer: business code uses the interface, only `SqliteConfigStore` knows SQLite. It holds one table of (section, key, value), values in each caller's own text form. Every call is one transaction; `Update` takes the write lock before it reads, so a read-modify-write never interleaves with another. WAL journaling lets reads run beside a write. The app opens it through `ConfigDatabase.Store`; the `UCU_CONFIG_DB` environment variable points it at another file (the test project and the page harnesses do, so they never touch the user's settings).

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

Earlier builds kept these in .NET's per-version `user.config`. While the database holds no settings, startup takes them from the newest version's `user.config` once (`UserConfigImport`); settings no longer declared are dropped. That import goes away once installs have moved.

## `%APPDATA%/UCU`

| File | Owner | Content |
| --- | --- | --- |
| `fancontrol_settings.json` | `FanControlSettingsService` | Two fan profiles, each with unified/split EC curves, thresholds and smart-fan configuration: Air at the top level, Water in a `"Water"` object. Each has its own named curves in `CustomCurves` (name and 11 zone duties); `UnifiedPreset`, `CpuPreset` and `GpuPreset` name one of them or a read-only default (Silent, Balanced, Performance, Full Speed, Off). |
| `keyboard_settings.json` | `KeyboardSettingsService` | Keyboard power, brightness, effect, colors, per-key data, idle behavior. |
| `keyboard_saved_settings.json` | `KeyboardSettingsService` | Pre-Adaptive keyboard state used to restore an override across restart. |
| `bs2pro_settings.json` | `FlydigiCoolerHidService` | HID cooler fan/RGB/device/curve settings. |
| `bs1_settings.json` | `FlydigiCoolerBleService` | BLE cooler settings. |
| `adaptivePresets.json` | `AdaptivePresetManager` | Adaptive Mode's settings per game: base preset, overrides and their values. Builds before kept it by the install folder (`Settings.Default.Path`, which has no trailing separator, so the file was `...\currentadaptivePresets.json`); `AdaptivePresetManager.OpenDefault` moves it here once. |
| `adaptive_custom_apps.json` | `AdaptiveCustomApps` | Games and apps added to Adaptive Mode with Browse: a name, a path, and whether the path is a folder. |
| `adaptive_removed_games.json` | `AdaptiveRemovedGames` | Names of discovered games the user removed from Adaptive Mode. |
| `watercooler_settings.json` | `WaterCoolerService` | Hydro UI connection, pump/fan/RGB/smart-mode state, including the Smart Mode curve (`smartModeCurve`: fan % and pump voltage every 5 °C from 30 to 100 °C), `smartModeHysteresis` (°C) and `smartModeDwellSeconds`. The user's own curves are in `smartModeCurveProfiles`, and `smartModeCurveProfile` names the running one ("Default" is read-only, `HydroSmartCurve.CreateDefault`); `smartModeCurve` stays a copy of it for older builds. |

Most of these stores return defaults when files are absent or unreadable. Writes are not uniformly atomic: the central backup importer and overlay store use temporary-file replacement, while several individual settings services write directly.

## `%LOCALAPPDATA%/UCU`

| File | Owner | Content |
| --- | --- | --- |
| `power_profiles.json` | `PowerProfileStore` | Custom power profiles: id, category (Office, Gaming, Turbo), name, `Air` and `Water` settings (each may name a fan curve in `FanCurveProfile`; `Water` also a pump curve in `CoolingCurveProfile`), the keyboard and light bar the profile sets (`Keyboard`, `LightBar`; null when it sets none), and the old Custom keys a migrated profile still answers to (`LegacyKeys`). The read-only Default profiles are not stored. |
| `custom_presets_normal.json` | `CustomPresetStore` | Five custom Normal-mode CPU/GPU profile slots (pre-category; read once by the migration). |
| `custom_presets_boost.json` | `CustomPresetStore` | Five custom Boost-mode CPU/GPU profile slots (pre-category; read once by the migration). |
| `vf_presets.json` | `VfCurvePresetStore` | V-F curve preset slots. |
| `vf_stock.json` | `VfStockCurveStore` | Captured stock V-F points. |
| `overlay.json` | `OverlaySettingsStore` | Overlay visibility, metrics, refresh, scale, opacity, placement and hotkeys. |
| `shortcuts.json` | `ShortcutStore` | User shortcut map (U-204): chord -> vetted action. The record is the file; the store sanitises on load (unparseable chord, duplicate chord first-wins, missing payload, 32-row cap) and quarantines a corrupt file to `.bak`. |
| `oem-takeover-journal.json` | `Services/OemTakeoverService` | User-scope takeover journal (U-203): HKCU Run renames, UWP AppModel `State`, StartupApproved flag bytes - "mutations not yet undone". Merged with the engine journal for the UI. |
| `icc/` | `Scripts/Misc/Display` | Imported ICC profiles (U-205), validated before they land here and offered next to Windows' own set. Per-user because the spool folder needs administrator rights. |
| `logs/ucu_log<yyyyMMdd>.txt` | `App` (Serilog file sink) | Structured diagnostic log; daily rolling, 8 MiB per file. Written per user because a per-machine install cannot write its own directory; an unwritable folder degrades logging to the console rather than failing startup. The **Logs** page (footer, below Settings) shows the same entries live: `Services/LogStream` is a third Serilog sink that keeps this session's last 5,000 entries in memory and pushes new ones to the page. The page has search and Ctrl+C copy, and it never reads the file. |

`CustomPresetStore.MigrateLegacyFile` copies the earlier `custom_presets.json` representation into the Normal-mode store when needed.

The first load without `power_profiles.json` builds it from both slot files (`LegacyCustomPresetMigration`). Each saved slot becomes a Gaming profile named "Custom N", or "Custom N Boost" for the Boost pool, with Air and Water both set to the slot's values. Slots holding identical settings become one profile. The slot files are left as they are, so an older build still finds them.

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
- Adaptive profiles.
- Flydigi preset data.
- Normal/Boost custom preset stores (the slots the power profiles migrated from).
- Power profiles (`power_profiles.json`); a backup made before them restores none, and the profiles on disk stay.
- V-F presets and stock curve.
- Overlay, fan, keyboard, Flydigi, and watercooler settings.
- Most user-scoped .NET settings.

Runtime-only settings such as `FirstBoot`, migration flags, and transient tracking flags are intentionally excluded.

Import validates the top-level shape, accepts legacy version `1`, prepares data before writing, and uses temporary-file replacement. Legacy preset-file writes are rolled back if the grouped operation fails. Other grouped locations are written after preparation but do not share one cross-location transaction.

## Data migration rules

| Migration | Rule |
| --- | --- |
| .NET settings | Framework `Upgrade()` once per application version. |
| Custom presets | Legacy single file becomes Normal-mode file if Normal is absent. |
| Adaptive GPU | Flat GPU fields become `GpuNormal` and `GpuBoost`; old V-F name is not converted into offsets. |
| Adaptive CPU/GPU | The CPU fields and `GpuNormal` move into both tuning halves (`TuningAir`, `TuningWater`), each half keeping its own external tuner profile; the CPU and GPU switches keep their values. Games saved later with one CPU/GPU switch (`TuningEnabled`) load with both on. |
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
