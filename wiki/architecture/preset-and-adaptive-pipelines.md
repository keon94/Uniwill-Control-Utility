# Preset and Adaptive Mode Pipelines

## Preset types

UCU has three related but distinct profile systems:

| System | Storage | Trigger | Scope |
| --- | --- | --- | --- |
| Category defaults | Firmware + the laptop's `Chassis` definition | Presets page, tray, automation, resume | The firmware's own Office, Gaming and Turbo modes; read-only, shown as "Office (Default)". |
| Custom profiles | `ucu.db`, section `power-profiles` | Presets page, tray, automation, resume | Named profiles inside a category, each with an Air and a Water set of CPU/GPU/V-F values. A set can also name a fan curve and, for Water, a cooling curve (see [Preset curves](#preset-curves)). |
| Adaptive profiles | `ucu.db`, section `adaptive-games` | Window events and a 5 s apply timer in the Adaptive page | One of the user's presets, or CPU, GPU, EC fans and Hydro UI of its own; Flydigi, keyboard, light bar. |

The code also retains legacy `PresetManager` files in the application directory for backup/import compatibility.

## Categories and profiles

A preset is a **category** (Office, Gaming, Turbo) and, inside it, either the category's read-only **Default** or one of the user's **profiles**. Everywhere in the UI it is named "Category (Profile)": "Gaming (Default)", "Gaming (Quiet)". The stored key (`presetProfile`, automations, shortcuts) is the category name for a Default, as before categories existed, and `profile:<id>` for a profile; `PowerProfileKey` builds and parses both, and `PresetProfiles.Resolve` turns any key into a selection.

A category is a firmware base mode: applying any of its presets first selects that OEM mode, and a profile then applies its own values on top of it. A Default applies nothing more, so CPU limits, GPU TGP and fans stay with the firmware's per-mode table.

**Applying a preset sets everything.** Whatever it does not set, and all of a Default, goes back to the system's own value: what the machine had when it started. So nothing of the preset before it stays. The system's own is, per part:

| Part | The system's own |
| --- | --- |
| CPU limits, Curve Optimizer, frequency window | below |
| GPU, App-based | the driver's 0 offsets, the firmware mode's TGP |
| GPU, External | the tool's profile chosen in Settings ([GPU tuners](gpu-tuners.md)) |
| Fans | the firmware's table for the mode ([Fan ownership](#fan-ownership-at-startup)) |
| Pump, keyboard, light bar | what their page had before presets set it (`BeforePreset`): the pump's curve, the lighting profile |

The devices of the last row can't be read back, so `BeforePreset<T>` notes the page's values just before the first preset writes over them, in the config store (`pump-before-preset`, `keyboard-profiles-before-preset`, `light-bar-profiles-before-preset`). They go back, and the note is dropped, when a preset applies that sets none.

A Default does write some things back: the settings of the system itself. `AppendSystemCurve` puts every core's Curve Optimizer back to the offsets the BIOS started the CPU with, on every Default apply. The SMU keeps the last offsets it was given, so without this a profile's undervolt carries over. That happened on 2026-12-10: −40/−25, tuned at 125 W, stayed live under Office's 45 W and crashed the machine. The CPU frequency window goes back the same way, on Intel too.

`SystemSettings` knows those values. It reads them once per boot, before the first preset writes anything, into the `system-settings` section of the config store: `cpu-curve` (one offset per core, relative to the factory curve, from the SMU query `get-coper-options`), `cpu-max-frequency` and `cpu-min-state` (the power plan's, on AC and battery). A setting can outlive a reboot, as the power plan does, so each UCU write is recorded first (`<setting>.written`) and a boot that starts with that value keeps the system value known before. An update from a build without the record waits for the next boot. Until a value is known, the factory curve and Windows' Balanced defaults stand in. Power limits are not recorded: the firmware has its own per performance mode. Neither are GPU offsets: the driver starts at 0.

A profile can do the same part by part on the Presets page: **Power limits** off runs the category's stock limits (and leaves the EC limits to the firmware mode), the **CPU Frequency** switch off and Curve Optimizer **Mode** **System** run the system's own (`CustomPreset.CpuPowerEnabled`, `CpuFrequencyEnabled`, `CpuCoMode.System`; `PresetProfileApplier.WithStockPower`). The values stay in the profile, greyed, for when the switch is on again. Under System the editor and the status card show its offsets read-only, as "0 | -5 (System)". Adaptive Mode keeps its own switches per card. On AMD, a profile set can hold the CPU clock inside a window with **CPU Frequency** in the CPU card, one slider with two thumbs (`RangeSlider`):

- **High thumb, the cap** (`CustomPreset.CpuMaxFrequencyMhz`, 0 = none, the top stop): `--cpu-freq-max=MHz` writes the active power plan's Maximum processor frequency (`PROCFREQMAX`).
- **Low thumb, the floor** (`CpuMinFrequencyMhz`, 0 = none, the bottom stop): `--cpu-freq-min=MHz` writes the plan's Minimum processor state (`PROCTHROTTLEMIN`). That setting is a percentage of the base clock (measured on a 9955HX3D: 100 % holds 2,500 MHz, the base clock, while boost still runs above it), so `CpuFrequencyRange.MinimumStatePercent` rounds the floor up to the percentage that holds it, and the low thumb stops at the base clock, marked on the track. No floor writes 5 %, the Balanced plan's default.
- **Idle states stay on.** Earlier builds had a **Keep cores awake** switch that turned them off (`IDLEDISABLE`) so a floor could pass the base clock; every core then idled at 5.2-5.3 GHz. It cost single-thread speed instead (CPU-Z on a 9955HX3D: 702 against 860): with no core in CC6, Precision Boost counts every core as active and loses single-core headroom, and a spinning idle thread takes half its SMT core. A per-core floor through the cores' own CPPC minimum (`MSR 0xC00102B3`) holds no better: Windows' `amdppm.sys` writes it back every 1-4 ms (measured on 2026-12-21). So the floor stops at the base clock, every apply writes `IDLEDISABLE` 0, and a saved floor above the base clock applies and shows as the base clock. Saved files may still hold `CpuKeepCoresAwake` and a `,1` command suffix; both are ignored. A preference those builds kept in `%LOCALAPPDATA%\UCU\plan_preference.txt` goes back with the next floor (`WindowsProcessorPower.PlanPreference`).
- Both go to AC and battery alike. Every profile apply sends its window, and every Default sends 0 for both, so no window outlives its profile. That replaces any battery values the plan had before.
- The slider runs from the CPU's lowest CPPC performance, which Windows logs at boot (Kernel-Processor-Power event 55, which also gives the base clock), up to the boost clock in the firmware's SMBIOS processor record. `CpuFrequencyRange` reads them. Without the boot record the bottom is the base clock; without the SMBIOS clock the row is hidden. AMD's CPPC highest performance is a preferred-core ranking, not a clock, so it can't serve as the top. A cap below the lowest performance runs at the lowest performance.

Each profile holds two complete sets of values, **Air** and **Water**. The Water set applies while a liquid cooler is attached (any registered `ILiquidCooler`), the Air set otherwise (`PresetProfiles.CurrentVariant`); attaching or detaching one re-applies the preset (see [Cooler and GPU-reset re-applies](#cooler-and-gpu-reset-re-applies)). The power sliders always offer their full range; a value above the laptop's stock limit is marked, not refused.

On the Presets page the category buttons show a category's Default, and the profile picker heading the editor lists the category's presets, Default first (gray). It is the curve pages' `CurveProfilePicker`: **+** adds a profile, named as asked, as a copy of what is shown; the pencil renames the shown one and **Delete** removes it, and a right-click on a profile in the list does either. A name the category already uses, Default included, is refused. A Default has no editor and no Air | Water tabs. The **Air | Water** tabs (`CoolingVariantTabs`, shared with Adaptive Mode) choose which set the editor shows; it opens on the set that would apply now. **Copy from Water** (or Air) puts the other set's values in the shown one as an unsaved edit: Save keeps them, Undo drops them. Showing a preset never applies it: the **Apply** button does, through the arbiter, and that also makes it the preset startup restores. Leaving a profile, switching tabs, Save and Apply each store the editor into the profile. Save and **Undo** are enabled only while the editor holds unsaved edits. Undo reloads the shown set from the profile, which holds what was last saved. Apply is enabled only while it would change something: the shown preset differs from what the last apply wrote, or there are unsaved edits to the set that applies now. "What the last apply wrote" is `PresetProfileApplier.LastAppliedStamp`: the preset's key, the cooling set and that set's values. It is empty after an apply that failed in any part, and when Adaptive Mode tunes over the preset. The tray lists each category as a submenu of its presets, and choosing one applies it at once. The laptop's Performance button goes to the next category (Office, Gaming, Turbo, and round again) and runs the preset last used there, or its Default (`PresetProfiles.InNextCategory`).

## Preset application

`PresetProfileApplier.ApplyProfileAsync` is the one apply for every trigger: the Presets page, the tray, the Performance button, power automations, the startup restore and resume all reach it through the arbiter. Its CPU/GPU translation runs in the UI process (SMU/Intel/NVIDIA backends); every EC field it touches (power ceilings, fan tables) travels as an RPC verb to the engine service.

```mermaid
flowchart TD
    Trigger[Page, tray, button, automation, boot or resume] --> Resolve[PresetProfiles.Resolve key]
    Resolve --> Mode[Category's OEM mode, power contract cleared]
    Mode --> Kind{Default or profile?}
    Kind -->|Default| SKU[SKU profile command, no clock offsets]
    Kind -->|Profile| Variant[Air or Water set, by cooler connection]
    Variant --> Build[Profile command string]
    SKU --> Translate[RyzenAdj_To_UCU.TranslateAsync]
    Build --> Translate
    Translate --> AMD[AMD SMU commands]
    Translate --> Intel[Intel power commands]
    Translate --> Nvidia[NVIDIA clocks and power]
    Variant --> VF{V-F offsets present?}
    VF -->|Yes| ApplyVF[Set power, apply curve, set power again]
    ApplyVF --> ECPL[AMD EC CPU limits via engine power verbs]
    VF -->|No| ECPL
    ECPL --> Curves[Select the curves the set names, or give the pump its own back]
    Curves --> Fans[The fan curve, or the firmware's table]
    Fans --> Lighting[The preset's keyboard and light bar profiles, or your own back]
```

### Stock power limits

`ThisLaptop.StockMode` gives what a category's Default runs, from the laptop's `Chassis` definition. On a laptop of no known vendor it is null, and the system keeps its own limits. All models share one table so far (`StockPower` in `Vendors/UCU.Vendors.Uniwill`), in watts:

| Category | AMD: sustained / boost | Intel: PL1 / PL2 | GPU TGP | Dynamic Boost |
| --- | ---: | ---: | ---: | --- |
| Office | 45 / 45 | 45 / 45 | 95 | Off |
| Gaming | 75 / 85 | 75 / 75 | 150 | Off |
| Turbo, air | 130 / 130 | 160 / 200 | 150 | 25 |
| Turbo, water | 160 / 160 | 160 / 200 | 150 | 25 |

With an RTX 5070 Ti, the TGP is 115 W in Gaming and Turbo.

### CPU Throttling Prevention

An AMD CPU above its TjMax, or on a power limit far too small for its load, does not slow a little: its clock collapses, to 0.6 GHz on a 9955HX3D. `CpuThrottlingPreventionService` lifts such a choke for a while (Settings, Advanced features; off by default, and on battery only with **Also on battery**).

- **When:** the clock is below the set threshold, the CPU has work to do, and it is at its TjMax or at its sustained power limit. Being at a limit with a healthy clock is normal and changes nothing. The clock is an average over each second, and what counts is the trend: choked for more than half of the last step time. One second against it raises, lowers and undoes nothing.
- **What:** each step time the limit in question goes up one step, to the preset's maximum at most (`CustomPreset.CpuSustainedCeiling`, `CpuTjMaxCeiling`: the second thumb of both sliders; 0 means none). Against heat the CPU fan is the other means. TjMax and the fan take turns, in the order set: the second starts when the first has no room left.
- **The fan's maximum** (**TjMax Fan Boost** in Fan Control) is a second curve of each custom fan curve (`CustomFanCurve.MaxDuties`), drawn dashed on the CPU graph. `RaisedFanCapability` wraps the app's `IFanCapability`, remembers the last curve written and writes it again with the increase, each zone to its own maximum. The firmware's table and the read-only curves have no maximum and are never raised.
- **Back:** once the clock has been healthy for the hold time, everything steps down in reverse order. A step down that chokes the CPU again is undone, and the next try waits twice as long, 10 minutes at most. TjMax only goes down once the CPU was cooler than the lower value for a whole step time: below the temperature it has, it chokes again within two seconds (measured on a 9955HX3D). So it can stay raised for as long as a heavy load lasts. With the fan first, the fan stays up as well until TjMax is back.
- **On battery** only TjMax and the fan are raised, never the power limit: the firmware has its own ceiling there and answers a higher request with less (`BatteryPowerPolicy`).
- **Ownership:** whoever writes CPU limits owns them. The preset pipeline calls `ReleaseAsync` before it writes, which puts the preset's own limits back, and `Watch` with the new ones after. Plugging the charger in or out, switching the feature off, closing UCU and the thermal failsafe (`PauseAsync`) put them back too. After a crash of UCU they stay raised until the next preset apply.
- The rule is `CpuChokeGuard` in `UCU.Core`, without hardware or clock. The binding temperature limit is `cHTC-temp`; `tctl-temp` alone changes nothing on a 9955HX3D, so both are written.
- While something is raised, `CpuRaisedSign` shows in the title bar. Its tooltip has the state (throttling, stabilizing during the hold time, cooling off), what is raised, and the next move with its countdown. Both come from the rule itself (`CpuChokeGuard.Outlook`), and follow each sample. The log lines start with `[CpuChoke]`.

### Command translation

Profiles are converted to a space-separated internal command language. `RyzenAdj_To_UCU.TranslateAsync` interprets this language and routes individual options to AMD, Intel, NVIDIA, display, affinity, and Windows processor-power implementations. The command string is also persisted as last-applied state for automation and restoration.

### V-F curve ordering

For NVIDIA custom profiles with curve offsets:

1. GPU power/EC ceiling is set.
2. Curve offsets are applied through the private clock-boost-table path — as the engine's `gpu.apply_vf_curve` verb, because the NVAPI write is privilege-gated (see [Hardware integration](hardware-integration.md)). The app's local NVAPI write is the fallback.
3. GPU power is set again in case the driver altered the EC ceiling.

The ordinary NVIDIA power command is omitted from the translated command when a V-F curve is active, preventing two competing application paths.

### GPU through an external tuner

While GPU tuning is External ([GPU tuners](gpu-tuners.md)), the external tool owns the GPU:

- Each cooling half of a profile names one of the tool's profiles (`CustomPreset.GpuTunerProfileId`).
- The command string carries no GPU token at all, and every `NvTuning` writer refuses, so no page can set GPU clocks or power behind the tool.
- After the CPU part, `GpuTuner.ApplyAsync` applies the half's profile and waits for the tool. A half with no profile, or one the tool no longer has, leaves the GPU as it is and logs it.
- A category's Default has no profile, so it leaves the GPU as the tool last set it.

### Fan ownership at startup

The curves live on the Fan Control page; a profile can only name one of them. The active preset decides whether the firmware or a curve drives the fans (`PresetFans`):

| Active preset | Fan owner | Writer |
| --- | --- | --- |
| A category's Default | firmware per-mode table | `ApplyOemStockMode`, nobody else |
| A profile whose half names no fan curve, or one deleted since | firmware, the category's table | `PresetFans.HandToFirmwareAsync`: selecting the mode does not stop custom tables, so the engine turns them off ([Restoring automatic control](../protocols/uniwill-ec-fan-control.md#restoring-automatic-control)). A Default's apply ends the same way. |
| A profile that names one | the Fan Control page's fan profile for the cooling attached now (config document `fan-control`) | `ApplyEcSettingsOnStart` at startup, and `PresetProfileApplier.ApplyFanPageSettingsAsync` at the end of the apply. A fan profile with Smart Fan Mode on starts its control loop there instead; one with it off stops a loop left running. |

### Preset curves

Each half of a profile can name a fan curve (`CustomPreset.FanCurveProfile`) and the Water half a pump curve (`CoolingCurveProfile`), in the editor's **Fan and Cooling Curves** card (`PresetCurvesCard`). A switch that is off stores null: the firmware runs the fans, and the pump gets back the Smart Mode and curve it had before presets set them. Each row is a `ProfileRow`, which Adaptive Mode's Fan Control and Hydro UI cards use too: it lists its page's curves (the Fan Control page's for that cooling, or the Hydro UI page's) and follows their renames.

- **Applying:** `PresetCurves.Select` runs inside every preset apply, just before the fans are written. It selects the curve on its page and saves it there. So a curve picked by hand runs until the next apply: startup, resume, a charger or cooler change, a GPU driver reset, or picking a preset.
- **Fan curve:** a default, or one of that cooling's own curves. It switches the page to Unified, so both fans run it. Smart Fan Mode stays as it is and follows the new curve.
- **Cooling curve:** it also turns Smart Mode on, because the pump follows a curve only there. The pump is touched only under Water.
- **Renamed curves:** the pages call `PresetCurves.RenameFanCurve` / `RenameCoolingCurve`, which puts the new name into every half of that cooling that names the curve.
- **Deleted curves:** a name that no longer exists counts as none and is logged, and the card shows its switch off.
- **Adaptive Mode:** a game's own Fan Control or Hydro UI settings win while they run. When the game's fan settings are lifted, the running preset's curves are selected again.
- **Defaults:** they are read-only and name no curves, so the firmware runs the fans and the pump gets its own back.

### Preset lighting

The Keyboard and Light Bar pages hold named profiles (`LightingProfiles`), as the Fan Control page holds curves. A page always has one selected; it shows it, runs it and saves every edit into it. There is no read-only default: a page starts with one profile, "Default", holding what it was set to, and the last one can't be deleted. A keyboard profile is a `KeyboardLook`; the idle timer, "off when unplugged" and BetterRGB's frame rate stay the page's own (`KeyboardSettings`), under its **All profiles** heading. A light bar profile is a `LightBarLighting`.

Presets and games only name one: `PowerProfile.KeyboardProfile` and `LightBarProfile`, picked in the editor's **Lighting** card, and `AdaptivePreset.KbProfile` and `LbProfile` in Adaptive Mode's Keyboard RGB and Light Bar cards, all with a `ProfileRow`. They are one per preset, not per half: Air and Water run the same, and Copy from leaves them alone. A switch that is off stores null.

- **Applying:** the last step of every preset apply (`DeviceApplier.ApplyPresetLighting`) puts the named profile on its page and runs it (`SelectForPreset`, `LightingApplier`). So, like a curve, one picked by hand runs until the next apply. A preset that names none, or one deleted since, gives the page back the profile it had before presets set it.
- **Renamed profiles:** `LightingProfiles.RenameKeyboard` / `RenameLightBar` put the new name into every preset and game that names it.
- **Adaptive Mode:** a game that holds a device keeps it, and presets leave that device alone meanwhile. Its keyboard profile shows on the Keyboard page, greyed, until the game ends; its light bar profile runs without going on the Light Bar page. When the game ends each page runs its own again, then the user's preset applies.
- **The tray's switches** turn the lights on or off until the next apply, or the next edit on the page. The profile keeps its own power state.
- **Light bar sync:** a keyboard streaming to the light bar (BetterRGB with light bar sync) owns the strip, so the light bar's profile waits on its page until the sync stops.
- **Hardware:** the light bar row shows only where the machine has one (`LightingApplier.HasLightBarAsync`) and Settings shows its page; a hidden row keeps what the preset saved.
### Air and Water fan profiles

Like a profile's halves, the page holds two fan profiles, **Air** and **Water**. Each is everything on the page: unified or split curves, presets and custom curves, temperature thresholds and Smart Fan Mode.

- **Which applies:** Water while a liquid cooler is attached, Air otherwise (`PresetProfiles.CurrentVariant`). `FanControlSettingsService.Load()` returns that one, so the tray, Adaptive Mode and the startup apply all act on the live profile. A loaded profile remembers its cooling (`FanControlSettings.Cooling`), and `Save` writes it back there.
- **Switching:** a cooler change re-applies the preset (see [Cooler and GPU-reset re-applies](#cooler-and-gpu-reset-re-applies)), and the apply ends with the other half's fans. Under a Default the firmware keeps them. The Adaptive override lift also applies the live half, since the cooler may have changed meanwhile.
- **Storage:** one config document, `fan-control`: Air at the top level, Water in a `"Water"` object. Until Water is first saved it reads as a copy of Air. A save goes through `ConfigDocument.Update`, so it rewrites only its own profile.
- **The page:** its **Air | Water** tabs choose the profile it shows; it opens on the live one. Applying an edit runs it on the live profile and only saves it on the other: nothing reaches the fans or the Smart Fan loop until its cooling is attached. Turbo and Restore act on the fans, so they first switch the page to the live profile.
- **Editing:** the page edits a draft (`_draft`), a detached copy of the settings in use (`_applied`). Everything on it waits: points, temperatures, profile choice, add, rename, delete, Unified and Smart Fan Mode. **Apply** saves the draft and runs it; **Undo** loads a new one. Both are enabled only while the two differ. The banner and the Smart Fan loop read `_running`, never the draft. Turbo, Reset Fan State and Restore Auto are actions on the fans and act at once. Switching tabs or leaving the page drops the draft, and so does a settings change from elsewhere (a preset, the tray). The Hydro UI page works the same way, through `WaterCoolerSettings.CopyPageSettings` and `TakePageSettings`; only Auto-connect, Standby and Water Fill act at once there.

`PresetFans.FirmwareRunsUnder(presetKey)` is the single rule for what a preset calls for, and `PresetFans.OnFirmware` says who runs the fans now. The startup fan apply asks the first; the resume path and the Fan Control page's Smart Fan restart on load ask the second. While the firmware runs them the page says so, and Apply runs its curve until the next preset apply.

Until 2026-12-14 a profile also carried a fan block. The preset editor silently copied the page into it on save, and every apply wrote that copy back into the page. So a page change lasted only until the next preset apply, and the field symptom was "the fan curve goes back to Balanced on every start". The block is gone; older files' `Fan*` entries are ignored on load. [Preset curves](#preset-curves) replace it with an explicit, optional name. History: runbook, "A preset applied at startup, but the fans ran the Fan Control page's values".

## Preset arbiter

Every preset-power-mode **intent** — startup restore, sleep-resume re-apply, tray selection, the physical Performance/Q-key button, the AC/battery automations and the Presets page's Apply — routes through `PresetArbiter` (app service) in front of `PresetProfileApplier`. The arbiter is one serialized execution gate plus the pure `UCU.Core\Supervision\PresetArbiterPolicy` (the OpenRevo power-arbiter rules, adapted to UCU's app-side preset composition; the engine stays preset-illiterate).

```mermaid
flowchart TD
    UI[Tray / Q-key / automation / boot / resume / cooler / GPU reset] -->|RequestAsync source+profile| Gate[Serialized gate]
    Gate --> Eval[Evaluate against live state]
    Eval -->|Its charger change was superseded| Drop0[Suppress]
    Eval -->|Boot grace: automation edge within 10 s| Drop1[Suppress]
    Eval -->|Adaptive running: edges + button yield| Drop2[Suppress]
    Eval -->|Same profile within 600 ms| Drop3[Suppress]
    Eval -->|Apply| Pipe[PresetProfileApplier.ApplyProfileAsync]
    Pipe -->|success| Last[Record last-applied + persist selection per source]
    Pipe -->|failure| Retry[Keep retry open: last-applied unchanged]
```

Rules, in evaluation order at the moment the gate is taken (a queued intent re-checks live uptime, the Adaptive flag, and last-applied state, so late-arriving startup noise is judged against the current clock):

0. **Superseded charger change:** an AC/battery intent carries its change's token (`PowerSourceTicket.Token`). If the charger moved again while the intent queued, it is dropped, whatever the other rules say. If it moved while the apply ran, the apply finishes but is not remembered for the debounce, so the next change's preset is never taken for a duplicate. A wake's re-apply carries a token in the same way, cancelled when the computer sleeps again.
1. **Boot grace (10 s):** AC/battery automation edges are dropped during the first seconds after app start — Windows emits uncalibrated power-status events while the WMI battery probe settles, and those used to race the startup restore. UI clicks, the Q-key button, boot restore, resume, and Adaptive are never grace-suppressed.
2. **Adaptive ownership:** while a running game's preset or CPU/GPU tuning replaces the user's preset (`AdaptiveGame.ReplacesPreset`), every change of the user's preset waits: a pick on the Presets page, in the tray or by shortcut, the AC/DC edges, the physical button and the cooler and GPU-reset re-applies. A pick or an AC/DC choice is saved, so it is what returns when the game ends. The preset the game itself runs is the exception: picking it (`PresetChoice`) applies its latest values at once, so it can be tuned while playing.
3. **Duplicate debounce (600 ms):** the same profile applied twice within the window applies once; a **failed** apply does not poison the state, so a retry of the same profile stays open.
4. **Persistence:** UI, Q-key, and automation intents persist the selection to `presetProfile`, and as the last used of its category to `lastUsedPresets` (`PresetProfiles.SaveChoice`); boot-restore and resume intents re-apply without overwriting the saved choice, and the Adaptive engine never writes it.

The Presets page's Apply, the tray and the startup restore all route through the pipeline; a direct-apply path that cannot must call `RecordApply` after applying so the debounce state stays honest against racing automation edges. Boot-time AC/DC restores are tagged `BootRestore` (grace never swallows them); only runtime power-status edges carry the automation tags, and their toasts fire only when `Applied` is true, so suppressed edges stay silent.

## Adaptive Mode

Adaptive Mode associates discovered games/applications with `AdaptivePreset` records. A profile can independently enable or disable each domain:

- One of the user's presets, its own or its parent's ([Base](#base-a-preset-or-a-parent)), in place of the CPU/GPU, EC fan and Hydro UI domains.
- CPU and GPU tuning (below).
- EC fan curves (fan-domain verbs).
- Flydigi fan and RGB behavior.
- Hydro UI pump, fan, and RGB behavior.
- Keyboard global/per-key lighting (HID session) and EC effects.
- Light-bar state (keyboard-domain verbs).

### Base: a preset or a parent

The page opens on the game's **Base** and the **Air | Water** tabs, then one card per override that goes on top. The base is one or the other: **Preset** (`AdaptivePreset.PresetKey`; null is Current) or **Parent Mode** (`AdaptivePreset.ParentMode`, the parent's name). Save stores only the chosen one.

- **Preset:** "Current preset" (no key) switches nothing: the user's own keeps running. Any other runs for the game in place of it: its firmware mode, tuning and [curves](#preset-curves).
- **Parent Mode** (`AdaptiveParents`): the game runs over another listed entry's settings. The list holds every entry whose folder contains the game's own folder or `.exe`, the nearest first ("Games" at `C:\Games` for `C:\Games\GTA San Andreas`). `AdaptivePreset.Over` lays one game's settings over its parent's: a section with Override on is the game's own, any other runs the parent's if the parent has it on, and the parent's preset runs underneath. A parent may be in Parent Mode itself; each step leads to an outer folder, so the chain ends. A parent removed from the list, or whose folder no longer holds the game, leaves the game on "Current preset".
- **Inherited sections while the game runs:** a greyed section's controls show the parent's values, so the tick applies them as it does the game's own (`Adaptive.ShownAsRun` says which sections run). A parent edited and saved while its game runs takes effect on the cores and the overlay at once, and on the rest when the game is shown again.
- **Overrides, each with its own Override switch:** the **CPU** card's **Power** (the CPU part of the game's tuning, below), **Frequency** (`AdaptivePreset.FrequencyEnabled`: the frequency part of the game's tuning, below) and **Affinity**, the **GPU** card (the GPU part of the tuning), **Hydro UI**, **Fan Control** and **Overlay**. They combine with any base preset; none switches another off.
- **Override off** (`OverridePart`, `Adaptive.Overrides.cs`): the section is greyed and shows what the base runs: the parent's own values where it has any, else the preset's half as it applies (`PresetProfileApplier.AsApplied`), its lighting profiles, or for a device it leaves alone, that device page's settings. It follows the Base picker, an edited preset and each preset apply. Save writes nothing for it.
- **Override on:** the section edits the game's own values. A game saved with the switch off has none, whatever its row still holds: switching it on starts both halves from the base's values. Off and on again before leaving the game brings its edits back.
- **Affinity** (`AdaptivePreset.AffinityEnabled`, `AffinityThreads`, `Adaptive.Affinity.cs`): the logical processors the game's processes may run on, numbered as Windows numbers them (`CoreAffinityPicker`, over `CpuTopology`): one toggle per thread, a core's two threads side by side, grouped by CCD with a box that picks the whole CCD. Each read of "Running adapted apps" (window events, a listed process exiting) gives them that mask, so processes the game starts later get it too; a process that stops being the game's, or the override going off, gets back the preset's CCD choice (`CpuAffinityManager.CurrentMask`) or every core. A whole preset apply re-gives it, since a CCD choice reaches every process. The CPU Frequency window still applies to every core: Windows keeps one clock policy for all cores of an efficiency class, and rewrites a core's CPPC request every 1-4 ms (measured on the 9955HX3D), so per-core clocks would mean fighting it. Processes protected by anti-cheat may refuse; that is logged.
- **Overlay** (`AdaptivePreset.OverlayEnabled`, `Overlay`, `Adaptive.Overlay.cs`): whether the overlay shows in this game, and its metrics. It covers the processes in "Running adapted apps" only: another app in front keeps the Overlay page's, shown or not (`OverlayState`). The show/hide shortcut acts on the overlay of the app in front, until the game ends or its overlay settings change. The refresh interval and shortcuts are always the Overlay page's. RTSS has to run before the game starts, so UCU starts it at startup when a game has its own overlay on. Turning the Overlay feature off in Settings hides the card and gives games no overlay.
- **Fan Control and Hydro UI** (`Adaptive.Curves.cs`): curves of the game's halves, as a preset names them, under the same Air | Water tabs: each half's fan curve (`CustomPreset.FanCurveProfile`), and Water's cooling curve (`CoolingCurveProfile`), with no switch of their own: a half that names none (or a curve deleted since) shows and runs the curve chosen on the page, also when the running preset leaves the fans to the firmware. While the game runs, the card on puts the live half's fan curve on both fans (`DeviceApplier.ApplyEcFanFromPresetAsync`, which the Fan Control page shows), and with the liquid cooler attached runs Water's cooling curve in Smart Mode (`PresetCurves.SelectCoolingCurve`). The Hydro UI card's RGB is the game's own. `DeviceApplier` notes the user's fan profile, Smart Mode and curve when a card takes the device, and puts them back when it gives it back. A curve renamed on its page is renamed in every game.
- **Saved fan and Hydro cards:** games saved while the cards held their own values (`EcFanPreset`, `WcCoolingCurve` and the rest, never written now) load with their stock fan curve in both halves, if the card was on, and their cooling curve in Water. Fixed pump and fan speeds, split CPU and GPU curves and a game's own Custom curve have no named curve to become, and are dropped.
- **A whole preset apply** (a base preset switch, a cooler, GPU-reset or charger change) writes the preset's own CPU values, window and curves over them, so the page puts the ones that are on back at its next tick (`Adaptive.OnPresetApplied`, on `PresetProfileApplier.Applied`).
- **The running preset:** `DeviceApplier.SetGamePresetAsync` sets `AdaptiveGame.Preset`. `PresetProfiles.RunningKey` is that key; else the preset a game's own CPU/GPU values run over (`AdaptiveGame.TunedPreset`); else the user's saved `presetProfile`. Code that asks what the machine runs (fan ownership, resume, the title bar, the tray) reads `RunningKey`. The saved selection is never overwritten.
- **Applying:** through the arbiter as `AdaptiveMode`. Cooler changes, GPU driver resets and charger changes re-apply the game's preset; without one they yield to Adaptive Mode.
- **Ending:** game exit or switch off puts back the curves the Fan Control and Hydro UI pages had, then applies the user's preset. App exit puts the curves back too. A curve picked on those pages meanwhile is not kept.
- **A deleted preset:** the base falls back to "Current preset".

### CPU and GPU tuning per game

A game's tuning is an extension of the running preset. It holds two halves, Air and Water (`AdaptivePreset.TuningAir` / `TuningWater`, each a `CustomPreset`), as a preset's: one set of **Air | Water** tabs (`CoolingVariantTabs`) under the base preset, with **Copy from**, shows the same half in every card. **Power** and the **GPU** card each hold a `PresetTuningEditor` showing and writing only its part (`PresetTuningEditor.Parts`): the CPU's power and thermal limits and Curve Optimizer, or the GPU's power, clocks, V-F curve and tuner profile. **Frequency** holds the window (`CpuFrequencyWindow`, the half's `CpuMinFrequencyMhz`, `CpuMaxFrequencyMhz`). `CoolingHalves` keeps the part editors (`ICoolingHalfEditor`) on one half, and the Presets page's editor too; Copy from writes the other half's values at once here, as every edit here is. **Affinity** is the game's, not a half's, and so are **Keyboard RGB** and **Light Bar**, which name a [lighting profile](#preset-lighting) each. The tick runs it when the name or the profile changes.

- **What applies:** while the game runs, the parts switched on (`CpuTuningEnabled`, `GpuTuningEnabled`, `FrequencyEnabled`) of the half for the cooling now (`PresetProfiles.CurrentVariant`) are applied through `PresetProfileApplier.ApplyTuningAsync(half, display, parts)`: the profile pipeline's CPU step (limits, Curve Optimizer, EC CPU limits), its GPU step (power and clocks or the V-F curve), the frequency window (`TuningParts.Frequency`), or any of them. A part not written keeps the running preset's values; so do the running preset's firmware mode (Office, Gaming or Turbo) and its fans.
- **Games saved with one CPU/GPU switch** load with both parts on; the oldest saves (own CPU and GPU fields) keep their two switches.
- **External GPU tuning:** a half's tuner profile applies; a half that names none keeps the running preset's profile.
- **Untouched parts:** a CPU or GPU part switched on but never edited (`CustomPreset.ChangedParts`) shows the running category's Default values and applies nothing, so that cooling keeps the preset's own values. A window never moved applies as it shows: no floor, no cap.
- **When it reapplies:** on a change only: an edit (edits of the running game apply live, and Save stores them), a cooler switch, or the GPU tuner switching. Resume reapplies too.
- **Saved windows:** games saved while the window was the game's own (`AdaptivePreset.CpuMinFrequencyMhz` and the rest, never written now) load with it in both halves; the oldest, with it in the halves and one tuning switch, load with Frequency on if that switch was.
- **Restore:** when any of the game's tuning stops applying (game exit, a switch off, a part reset to its defaults), `DeviceApplier.DisableCpuGpuOverrideAsync` applies the running preset again, whole, and what is still on goes back over it (`OnPresetApplied` clears the tuning key). Its firmware mode drops the game's EC limits and the power contract they noted; a Default then writes the stock CPU curve back.

### Games and apps

The picker lists what the launcher scan finds (`Game_Manager.syncGame_Library`: Steam, Epic Games, Battle.net, GOG Galaxy, the Microsoft Store and a few emulators), plus the apps added with **Browse**.

- The one **Add** button adds either: pick an `.exe`, or open a folder and choose Open to add the folder (`AdaptiveCustomApps.Picked` reads the dialog's answer; the file name it returns there is a placeholder). Both are stored by `AdaptiveCustomApps` in the config database, section `adaptive-custom-apps`. An `.exe` is named by the file's description, else its file name; a folder by its name. Either starts with the same preset a discovered game gets.
- An added app is merged into every scan (`Game_Manager.WithCustomApps`) and wins over a scanned game of the same name, because presets are keyed by name.
- Detection matches an added `.exe` by its full path, and an added folder by any process whose `.exe` sits in it or a subfolder. Paths are read with `QueryFullProcessImageName` (`ProcessImage`), which also works for most elevated processes. When Windows hides a path, an `.exe` falls back to its file name and a folder does not match. Added apps are never matched by a window title.
- Discovered games keep the looser match: an install-folder or executable-name match, then a window-title fallback.
- The remove button takes the shown game or app off the list, and Adaptive Mode stops detecting it (`Game_Manager.RemoveFromAdaptive`). An added app is deleted. A discovered game would come back with the next scan, so `AdaptiveRemovedGames` keeps its name in the config database, section `adaptive-removed-games`, and the page and detection read `Game_Manager.AdaptiveGames`, which leaves it out. The FPS overlay reads the whole library, so it still knows the game.
- While a removed game is installed, **Add** opens a menu: Browse, or put one of them back. The preset of anything removed stays, so its settings return with it.

### Detecting the running game

Detection runs on window events, not on a timer. `GameWindowWatcher` hooks top-level window show, hide, destroy and title changes with `SetWinEventHook` (no elevation needed). Every game shows a window, so its start and its exit both arrive this way.

- **Filtering:** an event counts only when the window's process or title belongs to a configured game (`AdaptiveGameDetector.IsGameWindow`), or when it closes or hides a game window already seen. Any other window costs one process lookup and is dropped, so a terminal or a media player changing its title triggers nothing.
- **Running adapted apps:** the page's top-right list shows the processes of `AdaptiveGame.Current`, whatever its cards do (`AdaptiveGameDetector.ProcessesOf`: the processes that match the game, else those showing a window with its name). It is read again after every detection, when a listed process exits and when the list opens.
- **A game exiting:** a listed process exiting (`ProcessExitWatch`) runs detection again, also for a game started as administrator: it waits with `SYNCHRONIZE` access, where `Process.Exited` asks for full access and is refused. A game hides its window before its process ends, and Windows sends no window event when the process does, so window events alone left Adaptive tuning for a game that had closed. A helper process that starts without a window appears at the next of these.
- **Nothing left to tell:** the last process can exit between detection seeing it and the list being read. A read that leaves a game set with no process watched, no game window open and no check due schedules one more detection.
- **Detection:** a counted event, after 500 ms of quiet, runs `AdaptiveGameDetector.Detect` once, with the same rules as the old 5 s scan:
  - a process match wins: the first game in list order with a running process, unless an entry nested in it matches one of the same processes (`Games\` and `Games\Foo\foo.exe` both match foo.exe): then the most specific wins, an exact .exe over any folder, a deeper folder over the one holding it;
  - only when no process matched, window titles count, and the longest matching game name wins;
  - games marked "Exclude from switching" are passed over.

  Each pass reads the process list once, instead of once per game.
- **Game exit:** a game that is gone keeps its settings for 10 s (a launcher restarting its game) before the user's own return. The watcher checks again when that grace ends.
- **Whichever page is open:** the watcher runs for as long as the Adaptive feature is on in Settings. One `Adaptive` page (a DI singleton, created at startup) lives as long as the app.
- **Rescans:** the watcher re-reads the open windows when it starts, when the game list changes and when a game is saved.
- **Known gap:** a game that never shows a window is not detected.

### Runtime loop

```mermaid
stateDiagram-v2
    [*] --> NoGame
    NoGame --> Tuning: A listed game opened a window
    Tuning --> Tuning: Another game is found, or the 5 s tick applies what changed
    Tuning --> NoGame: The game is gone for 10 s, or the feature is switched off
    NoGame --> [*]
```

With no game, Adaptive Mode touches nothing: the user's preset, pages and AC/DC automations rule. There is no start switch and no "Default" entry; every card of a new game is off, so listing a game changes nothing either. After a crash no game is tuned for until the user picks another preset (`CrashRecovery.Active`).

`Adaptive.Live` is true while the page shows the running game. Only then do its controls drive the hardware, so another game can be edited meanwhile. `SyncOverridesAsync` takes over the devices whose card is on and gives back the others when the game changes or ends.

The apply loop runs on its own 5 s timer while a game does, and it uses last-applied values to avoid writing unchanged state on every tick. Resume invalidates the cache so every enabled domain is applied again after firmware/driver state may have reset.

### Override ownership

`DeviceApplier` is the central ownership boundary between Adaptive Mode and manual device pages.

```mermaid
sequenceDiagram
    participant A as Adaptive Mode
    participant D as DeviceApplier
    participant P as Manual device page
    participant H as Capability proxy / device session

    A->>D: Enable domain override
    D->>D: Capture current user settings
    D-->>P: OverrideChanged(true)
    A->>D: Apply profile-specific settings
    D->>H: Send device commands (EC writes RPC to the engine)
    D-->>P: PresetApplied(values)
    A->>D: Disable domain override
    D->>D: Restore captured settings
    D->>H: Reapply restored state
    D-->>P: OverrideChanged(false)
```

Manual pages subscribe to these events so their controls reflect the active profile and can disable interaction when an Adaptive override owns the domain.

### Persistence across restart

Which game runs and what it overrides is held in memory only (`AdaptiveGame`, `DeviceApplier.Is…Overridden`); a restart detects the game again. Keyboard override state has a separate `keyboard-before-game` config document so the pre-override state survives process restart: `RestoreAfterOverride` puts it back at startup. Other domain state is held by service settings and in-memory snapshots; maintainers should validate restart behavior when changing override ownership.

## AC/DC and resume interaction

- AC/DC automations and the Q-key button are suppressed while a game replaces the preset (the preset arbiter enforces this ownership rule for every source).
- AC/DC automation edges within the 10 s startup grace window are dropped by the arbiter; the startup restore itself is a `BootRestore` intent and always applies.
- Resume re-applies the current profile through the arbiter (serialized against racing applies) and invalidates Adaptive diff tracking. Like every re-apply, it asks which preset runs when its turn comes (`RequestAsync` with a function), so a charger preset applied while it queued stays.
- Adaptive device domains then reapply on their next cycle.

## Cooler and GPU-reset re-applies

`PresetReapplier` re-applies the saved selection through the arbiter in two more cases. Both yield to Adaptive Mode, are never grace-suppressed and never change the saved selection.

- **Cooler attached or detached** (`CoolerChanged`). Coolers are seen only through `Services/Cooling/ILiquidCooler`: a name, `IsAttached` and an `AttachedChanged` event. `HydroUIService` (the LCT coolers over BLE) is the one implementation today; another vendor's cooler registers its own `ILiquidCooler` singleton and needs nothing else. `PresetProfiles.CurrentVariant` is Water while any registered cooler is attached. Each change restarts a 5 s settle wait; when it ends, the preset is re-applied only if the half now called for differs from `PresetProfileApplier.LastAppliedVariant`. A link that drops and comes back applies nothing. The coolers auto-connect during startup, before the host starts `PresetReapplier`. So on start it compares once as if the link had just changed, and a startup restore that ran before the cooler connected (and applied Air) is corrected.
- **GPU driver reset** (`GpuDriverReset`). An `EventLogWatcher` on the System log reports nvlddmkm 13, 14 and 153 and Display 4101. The reset drops the GPU's clock and V-F tuning, whether UCU or an external GPU tuner set it; the preset is re-applied 20 s after the last reset event. Nothing is polled.
- Device pages and tray menu read active override state to avoid presenting stale ownership.
- `PresetProfileApplier.Applied` is raised after every apply, from any source. The title bar's **Active Preset** box, the tray window (left click on the tray icon) and the top of the tray menu (right click) show the running preset, after an Air or Water icon for `LastAppliedVariant`. All three are a `RunningPresetLabel` bound to `RunningPreset`, which `MainWindow.ActivePreset.cs` refreshes. It adds "for {game}" while Adaptive Mode tunes for a game (`AdaptiveGame`, set by the Adaptive page).
- A part that fails is logged and the rest still applies, with no retry. The code that fails also calls `PresetApplyReport.Fail(part, message)`. The report belongs to one switch and travels with its async flow, also into the GPU tuner's background run, so a late failure never lands on a newer switch. While the last switch's report has problems, the title bar shows a warning sign next to the preset (`PresetWarningSign`) with the errors in its tooltip, and **Apply** on the Presets page is enabled to try again. Adaptive Mode's tuning clears the parts it rewrites.
  - It redraws only on events: `Applied`, `PresetProfiles.Changed` (a rename), a change of the `presetProfile` setting, and `AdaptiveGame.Changed`. So a cooler re-apply shows up as it happens.

## Data migration



- Backup import supports current format and a legacy v1 format.

## Extension guidance

When adding a new Adaptive-controlled domain:

1. Add explicit enable/state fields to `AdaptivePreset` with backward-compatible defaults.
2. Add an override ownership flag, capture/restore path, and events to `DeviceApplier`.
3. Route both Adaptive writes and manual-page synchronization through the coordinator.
4. Define restart and resume behavior.
5. Include the domain in backup/export if it has durable state.
6. Add tests at the storage, ownership, diff-tracking, and hardware-adapter boundaries described in [Testing Strategy](../project/testing-strategy.md).

[Back to documentation index](../README.md)
