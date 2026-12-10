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

UCU runs as the standard user and never asks for a UAC prompt. To apply a profile it uses `ScheduledTaskService.RunOneShotHighestPrivileges`: a one-shot task registered for the current user at Highest privileges. The Task Scheduler runs it with the user's full token, and the task is deleted afterwards. This is the same route UCU uses for the touchpad's admin flow. For an administrator account it crosses no boundary that user-level code couldn't already cross. The task runs whatever file is at the located path, so mVolt+ should be installed where only trusted software can write.

Applies are serialized, because they share one task name. Success is mVolt+'s exit code 0.
