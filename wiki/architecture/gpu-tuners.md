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

Two settings, both changed only through `GpuTuner`, which raises `Changed` so the pages follow:

- `ExternalGpuTuner`: which tool External means, or empty for None. It is set in Settings → Feature control → **External GPU Tuner**, which lists None and every supported tool; a tool that is not installed is listed but cannot be picked. Choosing None also switches tuning back to App-based.
- `UseExternalGpuTuner`: App-based or External. It is switched at the top of the Presets page's GPU card. The switch shows only when a tool is chosen, and External is disabled while that tool is not installed.

On the Presets page, App-based shows all of UCU's own GPU controls: TGP, Dynamic Boost, the curve editor and the clock offsets, and UCU writes them all (`GpuTuner.OwnsClocks`). The separate "GPU clock control" switch in Settings is gone: External is the one way to keep UCU off the GPU, so a preset no longer shows clock sliders that never apply. External collapses them to one "{tool} profile" picker per cooling half. A tool without profiles shows a single disabled "Default".

`GpuTuner.External` is the tool that owns the GPU now: External is on, a tool is chosen, and that tool is installed. A settings file from before these settings existed has only `ControlGpuWithMVolt`. It reads as "mVolt+, External" and is rewritten into the two settings on the first change.

While `GpuTuner.External` is set:

- Every GPU writer in `NvTuning` (clocks, maximum clock, power limit, V-F curve writes and resets, undervolt curve) returns without writing and logs `skipped, <tool> tunes the GPU`. That covers the Presets page, Adaptive Mode, automations and the startup restore. `ExternalGpuTunerOwnershipTests` keeps every writer gated.
- A preset's command string carries no GPU token. After the CPU part, `GpuTuner.ApplyAsync` applies the profile the cooling half names (`CustomPreset.GpuTunerProfileId`). A half with no profile, or one the tool no longer has, leaves the GPU as it is and logs it.
- The firmware mode a category selects still sets the EC's own GPU table.
- The thermal failsafe's emergency GPU power reset talks to the EC directly and is not gated: it is a safety path.

Adaptive Mode follows the same switch. A game's CPU/GPU card is the Presets editor, so while tuning is External each of its Air and Water halves picks a tool profile (`CustomPreset.GpuTunerProfileId`).
- A half that names no profile keeps the running preset's own profile for that cooling (`PresetProfileApplier.GpuTunerProfileOf`).
- The half for `PresetProfiles.CurrentVariant` is handed to the tool only when it changed, so a cooler switch mid-game changes the profile too.
- Lifting the game's tuning applies the running preset again, and with it the preset's own profile (`DeviceApplier.DisableCpuGpuOverrideAsync`).

`CustomPreset.GpuTunerProfileId` was called `MVoltProfileId` before. Profiles saved under that name still read, through a read-only alias, and are written back under the new name.

## mVolt+ (`UCU.GpuTuners/MVolt`)

mVolt+ is a third-party NVIDIA tuning tool with a command line. `MVoltTuner` (`Id` `mvolt`) supports profiles.

### Finding the install (`MVoltLocator`)

UCU looks for `mVolt+.exe` in this order:

1. In each `PATH` directory, directly or through a scoop shim (`mvolt.shim`, whose `path = "…"` line names the exe).
2. In scoop's default location: `%SCOOP%` or `%USERPROFILE%\scoop`, then `apps\mvolt\current\mVolt+.exe`.

Saved profiles live in `Data\profiles` beside a portable install, otherwise in `%APPDATA%\mVolt+\profiles` or `%LOCALAPPDATA%\mVolt+\profiles`. An install without a profiles folder is ignored. The lookup runs once per app run.

### Profiles (`MVoltProfileCatalog`)

mVolt+ keeps one JSON file per GPU, named after the VBIOS and the PCI identity. UCU reads `adapter_id`, `gpu_name` and each profile's `id` and `name`; everything else in the file belongs to mVolt+. Its backups (`*.json.bak`, `*.json.before-….json`) are skipped. The profiles offered are those of the first adapter that has any.

### Applying (`MVoltClient`)

UCU starts `mVolt+ --profile <id>` "as administrator" (shell `runas`, no window) and waits up to 60 s for it to exit. It then runs `mVolt+ --boost-lock off` the same way.

- A profile can carry boost lock (`clock_lock.boost`), which holds the GPU at its top clock even when idle. A preset sets clocks and power, never that lock.
- mVolt+ won't combine `--profile` with a direct control, so the release is a second call.
- The release runs on every apply, so it also turns off a boost lock set in mVolt+'s own window.

- An elevated UCU, which is how it normally runs, starts it directly with no prompt.
- An unelevated UCU gets Windows' own consent prompt; declining it is a failed apply.
- Applies are serialized, so two presets never race on the GPU.
- Success is exit code 0 from both calls. Any other code, or no exit within 60 s, is a failed apply. The failure names the call that failed.

It runs whatever file is at the located path, so mVolt+ should be installed where only trusted software can write.
