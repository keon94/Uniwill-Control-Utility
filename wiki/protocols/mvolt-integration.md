# mVolt+ integration

mVolt+ is a third-party NVIDIA tuning tool with a command line. UCU can hand GPU tuning to it instead of applying its own clock and power settings. This page covers how UCU finds mVolt+, reads its profiles and applies one (`Services/MVolt`).

## Finding the install (`MVoltLocator`)

UCU looks for `mVolt+.exe` in this order:

1. In each `PATH` directory, directly or through a scoop shim (`mvolt.shim`, whose `path = "…"` line names the exe).
2. In scoop's default location: `%SCOOP%` or `%USERPROFILE%\scoop`, then `apps\mvolt\current\mVolt+.exe`.

Saved profiles live in `Data\profiles` beside a portable install, otherwise in `%APPDATA%\mVolt+\profiles` or `%LOCALAPPDATA%\mVolt+\profiles`. An install without a profiles folder is ignored.

## Profiles (`MVoltProfileCatalog`)

mVolt+ keeps one JSON file per GPU, named after the VBIOS and the PCI identity. UCU reads three things from each file:

- `adapter_id` and `gpu_name`;
- the `profiles` array, using each profile's `id` and `name`. Everything else in the file is mVolt+'s business.

mVolt+'s backups (`*.json.bak`, `*.json.before-….json`) are skipped. The profiles shown are those of the adapter that `--status` reports. If that adapter has no file, the first adapter with profiles is used.

## Commands (`MVoltClient`)

| Command | Elevation | Used for |
| --- | --- | --- |
| `--status` | none | The active profile name and adapter id, as JSON. |
| `--profile <id>` | administrator | Applying a saved profile. It cannot be combined with direct tuning flags. |

To apply a profile, UCU starts `mVolt+ --profile <id>` "as administrator" (shell `runas`, no window) and waits up to 60 s for it to exit. When UCU itself runs elevated, which is how it normally runs, that starts mVolt+ directly with no prompt. An unelevated UCU gets Windows' own consent prompt, and declining it is logged as a declined apply. It runs whatever file is at the located path, so mVolt+ should be installed where only trusted software can write.

Applies are serialized, so two presets never race on the GPU. Success is mVolt+'s exit code 0; any other code, or no exit within 60 s, is logged as a failed apply.

## Who owns the GPU (`MVoltGpuControl`)

"Control GPU with mVolt+" is one setting (`ControlGpuWithMVolt`), switched from Settings → Feature control or from the top of the Presets page's GPU card. It only takes effect when mVolt+ is installed. While it is on, mVolt+ owns the GPU and UCU writes nothing to it:

- Every GPU writer in `NvTuning` (clocks, maximum clock, power limit, V-F curve writes and resets, undervolt curve) returns without writing and logs `skipped, mVolt+ controls the GPU`. That covers the Presets page, Adaptive Mode, automations and the startup restore, whichever of them asks. `MVoltGpuOwnershipTests` keeps every writer gated.
- The Presets page disables TGP and Dynamic Boost, replaces the curve editor and clock sliders with an mVolt+ profile picker per cooling half, and shows "mVolt+" for the GPU power on the status card. The Extra GPU power card's Unlock is disabled; Restore stock stays available, so an override applied earlier can still be removed.
- A preset apply runs the cooling half's mVolt+ profile after the CPU and fan parts. The firmware mode a category selects still sets the EC's own GPU table.
- The thermal failsafe's emergency GPU power reset talks to the EC directly and is not gated: it is a safety path.
