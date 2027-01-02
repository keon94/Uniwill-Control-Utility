# GPU tuners

Two kinds of GPU tuner set the GPU's clocks and power:

- **App-based**: UCU's own tuning. It covers core and memory offsets, the V-F curve, TGP and Dynamic Boost, written through `NvTuning` and the EC.
- **External**: a tuning tool outside UCU. When it is in use, the tool owns the GPU, and each preset names one of the tool's profiles.

The two never mix. While tuning is External, UCU writes nothing to the GPU.

## The module (`UCU.GpuTuners`)

External tuners live in their own assembly, one folder per tool. The app programs only against the contract, and no tool can reach into the app: the assembly has no app, WPF or settings types.

| Type | Role |
| --- | --- |
| `IExternalGpuTuner` | The contract. `Id` is the stable key saved in settings. Also `DisplayName`, `IsInstalled`, `SupportsProfiles`, `Profiles()` (reads only) and `ApplyAsync(profileId)`, which waits for the tool. |
| `GpuTunerProfile` | A profile: applied by id, shown by name. |
| `GpuTunerApplyResult` | `Applied`, `NotInstalled`, `UnknownProfile` or `Failed`, with a detail fit for a log line. |
| `ExternalGpuTuners.All` | Every supported tuner. Adding a tool means one folder and one line here. |

Profiles are optional. A tool without them has one setup: UCU calls `ApplyAsync(null)`, and the Presets page shows a single, disabled "Default".

## Choosing (`Services/GpuTuner`)

Three settings, all changed only through `GpuTuner`, which raises `Changed` so the pages follow:

- `ExternalGpuTuner`: which tool External means, or empty for None. It is set in Settings → Feature control → **External GPU Tuner**, which lists None and every supported tool; a tool that is not installed is listed but cannot be picked. Choosing None also switches tuning back to App-based.
- `ExternalGpuTunerSystemProfile`: the tool's profile that stands for the GPU's stock settings, chosen under the tool as **System GPU profile**. Every Default, and every half that names no profile, applies it, because UCU can't write stock values itself while the tool owns the GPU. The Presets page shows it as "System (Stock)". Choosing another tool clears it.
- `UseExternalGpuTuner`: App-based or External. It is the **External GPU Tuner** toggle at the top of the Presets page's GPU card: off is App-based, on is External. The toggle shows only when a tool is chosen, and it is disabled while that tool is not installed.

On the Presets page, App-based shows all of UCU's own GPU controls: TGP, Dynamic Boost, the curve editor, the clock offsets and Extra GPU power (`GpuUnlockCard`, one setting for the whole machine, so Adaptive Mode does not show it). UCU writes them all (`GpuTuner.OwnsClocks`). The separate "GPU clock control" switch in Settings is gone: External is the one way to keep UCU off the GPU, so a preset no longer shows clock sliders that never apply. External collapses them to one "{tool} profile" picker per cooling half. A tool without profiles shows a single disabled "Default".

`GpuTuner.External` is the tool that owns the GPU now: External is on, a tool is chosen, and that tool is installed. A settings file from before these settings existed has only `ControlGpuWithMVolt`. It reads as "mVolt+, External" and is rewritten into the two settings on the first change.

While `GpuTuner.External` is set:

- Every GPU writer in `NvTuning` (clocks, maximum clock, power limit, V-F curve writes and resets, undervolt curve) returns without writing and logs `skipped, <tool> tunes the GPU`. That covers the Presets page, Adaptive Mode, automations and the startup restore. `ExternalGpuTunerOwnershipTests` keeps every writer gated.
- A preset's command string carries no GPU token. After the CPU part, `GpuTuner.QueueApply` applies, in the background, the profile the cooling half names (`CustomPreset.GpuTunerProfileId`). A half with no profile, and a Default, apply the system's (`GpuTuner.SystemProfileId`). With none chosen in Settings, or a profile the tool no longer has, the GPU stays as it is and the log says so.
- The firmware mode a category selects still sets the EC's own GPU table.
- The thermal failsafe's emergency GPU power reset talks to the EC directly and is not gated: it is a safety path.

Adaptive Mode follows the same switch. A game's GPU card is the Presets editor's GPU part, so while tuning is External each of its Air and Water halves picks a tool profile (`CustomPreset.GpuTunerProfileId`).
- A half that names no profile keeps the running preset's own profile for that cooling (`PresetProfileApplier.GpuTunerProfileOf`).
- The half for `PresetProfiles.CurrentVariant` is handed to the tool only when it changed, so a cooler switch mid-game changes the profile too.
- Lifting the game's tuning applies the running preset again, and with it the preset's own profile (`DeviceApplier.DisableCpuGpuOverrideAsync`).


## mVolt+ (`UCU.GpuTuners/MVolt`)

mVolt+ is a third-party NVIDIA tuning tool with a command line. `MVoltTuner` (`Id` `mvolt`) supports profiles.

### Finding the install (`MVoltLocator`)

UCU looks for `mVolt+.exe` in this order:

1. In each `PATH` directory, directly or through a scoop shim (`mvolt.shim`, whose `path = "…"` line names the exe).
2. In scoop's default location: `%SCOOP%` or `%USERPROFILE%\scoop`, then `apps\mvolt\current\mVolt+.exe`.

Saved profiles live in `Data\profiles` beside a portable install, otherwise in `%APPDATA%\mVolt+\profiles` or `%LOCALAPPDATA%\mVolt+\profiles`. An install with a profiles folder wins over one without; one without still counts as installed, with no profiles.

Every tuner in `ExternalGpuTuners.All` is wrapped in `ContainedGpuTuner`, the boundary to the third-party tool. A tool's files and process can change under UCU at any time, so whatever a tuner throws stops there:

- `IsInstalled` reads as false.
- `Profiles()` reads as none.
- An apply returns `Failed` with the error, which the preset's toast and log already report.
- `ExternalGpuTuners.Faulted` carries the fault to the app log (`[GpuTuner] <tool> <call> failed`).

Only cancellation passes through, because it belongs to the caller. A new tuner needs no handling of its own.

The lookup runs on every use, because an update can move mVolt+ while UCU runs. On 2026-12-19 scoop moved `current` from 0.50.13 to 0.51.1, a version folder with no `Data\profiles`, and left the profiles in the old folder. UCU had cached the old path, so the Presets page crashed on the missing folder. Now a missing folder, or a file mVolt+ holds open, reads as no profiles. A preset that names a profile then logs it as unknown and leaves the GPU as it is.

### Profiles (`MVoltProfileCatalog`)

mVolt+ keeps one JSON file per GPU, named after the VBIOS and the PCI identity. UCU reads `adapter_id`, `gpu_name` and each profile's `id` and `name`; everything else in the file belongs to mVolt+. Its backups (`*.json.bak`, `*.json.before-….json`) are skipped. The profiles offered are those of the first adapter that has any.

### Applying (`MVoltClient`, engine verb `gpu.apply_tuner_profile`)

Applying a profile runs `mVolt+ --profile <id>`, which needs administrator rights. UCU runs unelevated (the logon task and the engine start it that way), so it asks the engine first.

1. **Through the engine, no prompt.** `ExternalGpuTuners.Host` (`Services/EngineTunerHost`, set at startup) calls `gpu.apply_tuner_profile` with the tuner id and the profile id. The engine (`Verbs/GpuTunerVerbs`) starts mVolt+ in the console user's session with that user's linked (full) token, no window, and waits up to 25 s for the exit code. This is the same route `rtss.start` uses.
2. **Here, with a prompt.** If there is no engine, the engine is unreachable, or it answers "not run", UCU starts the located mVolt+ "as administrator" (shell `runas`). An unelevated UCU then gets Windows' consent prompt; declining it, or letting it time out, is a failed apply. An elevated UCU (started from an elevated shell) gets no prompt. It waits up to 60 s.

The engine's guard, since it is a LocalSystem service starting a program with the user's full token:

- It runs only mVolt+'s own protected copy, `Program Files\mVolt+\<user SID>\<GPU>\mVolt+.exe`, which only administrators can write. mVolt+ keeps that copy for its elevated startup task. The scoop or PATH copy is user-writable and is never run there: that would let any unelevated process elevate itself through the engine.
- The caller sends no path and no arguments. The profile id must parse as a GUID and goes on the command line in canonical form.
- Anything else answers "not run" with a reason, and UCU falls back to step 2.
- It needs a user signed in at the console. In a Remote Desktop session the console has no user, so UCU falls back to the prompt.

In both routes, applies are serialized so two presets never race on the GPU, and success is exit code 0.

A failed apply is logged and shown as a toast ("mVolt+ profile not applied") and on the title bar's warning sign; the preset's own settings still apply. While the NVIDIA GPU is turned off, as GPU Power Saving does on battery, there is nothing to tune and the failure is only logged. On the engine route the engine reads mVolt+'s output, which on failure is a JSON line such as `{"success":false,"stage":"validation","error":"…"}`, and the toast and log carry that `error` text. The prompt route only knows the exit code.

### Waiting for the power budget (engine verb `gpu.wait_power_settled`)

F7 is the laptop's GPU power budget in the NVIDIA driver. The EC can republish it after the power mode is written, and mVolt+ fails when F7 moves during its write ("F7 power request: F7 changed …"). It then refuses every power cap until the user presses Reset, so UCU waits first and never retries.

- The engine (`GpuPowerSettle`) notes each power-mode write.
- F7 has settled when it stood still for 5 s and the last mode write is at least 10 s old. A new mode write starts those 10 s again.
- F7 is read once a second, and only while an apply waits.
- After 60 s without a settled or readable F7, mVolt+ is not run, and the "profile not applied" toast says why.
- Only the newest apply counts. A preset does not wait for its GPU profile. The next preset drops a waiting apply, and lets a running mVolt+ finish before it writes the power mode.
- With no engine there is no power-mode write, so mVolt+ runs at once.

The 5, 10 and 60 s are estimates. The engine log lines tagged `[PowerSettle]` give the time of every F7 change after the mode write. At the first measured startup (2026-12-23) F7 did not move at all, so the wait is a precaution: it has not been shown to prevent the failure. The firmware's own mode event (`AcpiTest_EventULong` 168) is not used, because it did not come for the mode writes seen.

Known failure: mVolt+ refuses every profile that sets a power cap with "A previous power-cap operation is incomplete" when its own power-cap lease (`Data\power-cap-<GPU>.txt`) was left unfinished. No UCU retry clears it. The user presses Reset in mVolt+'s Power cap (watts) tile.

## Resetting a GPU (`Services/GpuReset`, engine verbs `device.restart_dgpu` and `device.restart_igpu`)

A GPU can stay in a state its driver does not leave by itself, such as a power limit stuck at 95 W after a driver reset. **Settings → Advanced features** has **Reset dGPU** and **Reset iGPU** (`GpuResetRow`), which restart the device by hand. For the dGPU this has cleared that state without a Windows restart. UCU never does it on its own.

1. A GPU tuner apply that still waits is dropped, and hardware monitoring is parked: a poll on a handle from before the restart kills the process.
2. The engine runs `pnputil /restart-device` on that display device only, and waits up to 40 s for it to run again.
3. After 20 s for the driver to settle, the running preset is applied again, because the restart drops the GPU's tuning. What fails then shows on the title bar's warning sign.

Only one reset runs at a time. Programs on the dGPU close, and WSL loses it until WSL restarts. The iGPU usually drives the laptop's screen, so its confirmation says what to do if the picture stays black. A row is gray without that GPU, or while it is turned off. If a GPU does not come back, Windows must be restarted.
