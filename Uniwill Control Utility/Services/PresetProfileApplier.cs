using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using UCU.Contracts.Capabilities;
using UCU.Core.Power;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Scripts.GPUs.NVIDIA;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Applies power presets by their stored key (see <see cref="PowerProfileKey"/>) for the
    /// Presets page, the tray, automations, the hardware button and resume.
    ///
    /// A preset is a category's firmware mode plus, for a custom profile, the profile's own
    /// settings for the current cooling variant on top: the category's Default is the
    /// firmware mode alone.
    /// </summary>
    public static class PresetProfileApplier
    {
        /// <summary>Every preset key the user can pick, category by category, Default first.</summary>
        public static string[] GetProfileNames() =>
            PresetProfiles.Catalog.All().Select(s => s.Key).ToArray();

        /// <summary>The presets the Performance button cycles through: all of them.</summary>
        public static string[] GetCycleProfileNames() => GetProfileNames();


        /// <summary>
        /// True for a category's Default profile, which hands CPU limits, GPU power and the
        /// fans to the firmware's own per-mode table. The stored key is the bare category name.
        /// </summary>
        public static bool IsBuiltInProfile(string? profileName) =>
            PowerProfileKey.TryParseDefault(profileName, out _);

        /// <summary>
        /// True when the active preset owns the fans, so the Fan Control page's saved
        /// settings must NOT be written to the EC: a Default hands them to the firmware's
        /// per-mode table (field 2026-11-10: the page's Full Speed curve ran under a Default).
        /// A profile never owns them; it runs the page's global settings.
        /// </summary>
        public static bool ActiveProfileOwnsFans() => IsBuiltInProfile(PresetProfiles.RunningKey);

        /// <summary>
        /// Maps a category to OpenRevo's mode-apply case selector (0=Office, 1=Balance,
        /// 2=Beast). This is NOT the value written to 0x7AB: the per-mode signal is the
        /// literal written to 0x751 plus the 0x45B flag and the 0x7AB bit4 force, all
        /// derived inside EcEngine.ApplyOemStockMode.
        /// </summary>
        public static int OemModeIndexFor(PresetCategory category) => category switch
        {
            PresetCategory.Office => 0,
            PresetCategory.Gaming => 1,
            _ => 2
        };

        /// <summary>
        /// Builds a RyzenAdj command string for the given preset key: the SKU's CPU limits
        /// for a Default, the profile's CPU/GPU values for a profile. GPU power is skipped
        /// when the profile carries a V-F curve (power is applied separately through
        /// SetPowerLimit around the curve).
        /// <paramref name="startup"/> is the startup restore's flag: with
        /// "Apply GPU clock offsets at startup" off it emits the power limit without
        /// any clock write, so core/memory/V-F stay as the user left them; with
        /// "Apply CPU Curve Optimizer at startup" off it emits no Curve Optimizer
        /// token at all, so the CPU keeps the curve the user left it with. While an external
        /// GPU tuner is in use it emits no GPU token at all: power and clocks are the tuner's.
        /// Returns empty string for "None" or a key that names nothing.
        /// </summary>
        public static string BuildCommandString(string profileName, bool startup = false)
        {
            if (string.Equals(profileName, "None", StringComparison.OrdinalIgnoreCase) ||
                PresetProfiles.Resolve(profileName) is not { } selection)
                return string.Empty;

            if (PresetProfiles.SettingsFor(selection) is { } preset)
                return BuildTuningCommand(WithStockPower(preset, selection.Category), startup);

            var parts = new List<string>();
            BuildSkuProfileCommand(selection.Category, parts, SkipsGpuClocks(startup) || GpuTuner.IsExternal);
            return string.Join(" ", parts) + " ";
        }

        /// <summary>The command string of a profile half's CPU and GPU tuning. With a
        /// <paramref name="plan"/> (a live apply on AMD), the CPU part is written for the plan's
        /// power state; without one (the stored automation strings) it is the profile as saved.</summary>
        private static string BuildTuningCommand(CustomPreset preset, bool startup, PresetPowerPlan? plan = null, TuningParts tuning = TuningParts.All)
        {
            var parts = new List<string>();
            bool external = GpuTuner.IsExternal;
            bool skipClocks = SkipsGpuClocks(startup) || external;
            bool vfCurveActive = preset.VfCurveOffsets.Count > 0;
            BuildCustomCommandFromPreset(parts, preset,
                skipGpuPower: !tuning.HasFlag(TuningParts.Gpu) || external || (vfCurveActive && !skipClocks),
                skipClocks: skipClocks, skipCo: SkipsCurveOptimizer(startup), plan: plan,
                skipCpu: !tuning.HasFlag(TuningParts.Cpu), skipFrequency: !tuning.HasFlag(TuningParts.Frequency));
            return string.Join(" ", parts) + " ";
        }

        /// <summary>
        /// <paramref name="half"/> as it applies: with its power limits off, a copy that carries
        /// <paramref name="category"/>'s stock limits (the ones its Default writes) in their place.
        /// </summary>
        internal static CustomPreset WithStockPower(CustomPreset half, PresetCategory category)
        {
            if (half.CpuPowerEnabled)
                return half;

            CustomPreset stock = JsonSerializer.Deserialize<CustomPreset>(JsonSerializer.Serialize(half))!;
            (int pl1, int pl2) = StockCpuLimits(category);
            stock.CpuSustained = stock.IntelPl1 = pl1;
            stock.CpuBoost = stock.IntelPl2 = pl2;
            stock.CpuTjMax = StockTjMax;
            return stock;
        }

        /// <summary>
        /// A copy of what <paramref name="preset"/> runs for a cooling, for showing: a section switched
        /// off carries the system's own values. A Default gives an unedited half.
        /// </summary>
        internal static CustomPreset AsApplied(PresetSelection preset, CoolingVariant cooling)
        {
            if (preset.Profile?.For(cooling) is not { } half)
                return new CustomPreset();

            CustomPreset applied = JsonSerializer.Deserialize<CustomPreset>(JsonSerializer.Serialize(WithStockPower(half, preset.Category)))!;
            if (!half.CpuFrequencyEnabled)
                applied.CpuMinFrequencyMhz = applied.CpuMaxFrequencyMhz = 0;
            applied.CpuPowerEnabled = applied.CpuFrequencyEnabled = true;
            return applied;
        }

        private const int StockTjMax = 95;

        /// <summary>The CPU limits a category's Default runs: the SKU table's, else the fallbacks.</summary>
        private static (int Pl1, int Pl2) StockCpuLimits(PresetCategory category) =>
            SkuResolver.GetProfile(category.ToString().ToLowerInvariant()) is { } sku
                ? (sku.CpuPl1, sku.CpuPl2)
                : category switch
                {
                    // GPU power is firmware-owned for stock presets, so only the CPU limits are carried.
                    PresetCategory.Office => (45, 45),
                    PresetCategory.Gaming => (75, 85),
                    _ => (135, 135)
                };

        /// <summary>
        /// The power state this apply is written for, read once before anything is written,
        /// so the Curve Optimizer and the limits can never come from two different readings
        /// of the line. See <see cref="PresetPowerPlan"/>.
        /// </summary>
        private static PresetPowerPlan PlanFor(CustomPreset preset) =>
            PresetPowerPlan.For(
                (int)preset.CpuSustained, (int)preset.CpuBoost,
                onBattery: PowerSource.IsOnBattery(),
                cpuCeiling: BatteryPowerPolicy.EnvelopeFor(Family.TYPE == Family.ProcessorType.Intel).CpuWatts);

        /// <summary>
        /// The external GPU tuner profile <paramref name="profileName"/> applies now (its
        /// current cooling half's); null for a Default or a half that names none.
        /// </summary>
        public static string? GpuTunerProfileOf(string? profileName) =>
            PresetProfiles.Resolve(profileName) is { } selection ? PresetProfiles.SettingsFor(selection)?.GpuTunerProfileId : null;
        /// <summary>The cooling half the last apply used; null before the first apply.</summary>
        public static CoolingVariant? LastAppliedVariant { get; private set; }

        /// <summary>
        /// Raised after every preset apply, whoever asked for it (on the applying thread), so
        /// pages showing what runs can follow without polling.
        /// </summary>
        public static event EventHandler? Applied;

        /// <summary>
        /// The <see cref="StampOf"/> of what the last apply wrote in full. Null before the first
        /// one, after one that failed or skipped part of the preset, and once Adaptive Mode's
        /// tuning ran over it: then nothing vouches for what runs.
        /// </summary>
        public static string? LastAppliedStamp { get; private set; }

        /// <summary>
        /// What applying <paramref name="selection"/> would write now: its key, the cooling half
        /// that applies, and that half's values and the profile's lighting. Equal stamps write the same
        /// settings, so a preset whose stamp is <see cref="LastAppliedStamp"/> has nothing left to apply.
        /// </summary>
        public static string StampOf(PresetSelection selection)
        {
            string values = PresetProfiles.SettingsFor(selection) is { } half ? JsonSerializer.Serialize(half) : "default";
            string lighting = selection.Profile is { } p ? $"{JsonSerializer.Serialize(p.Keyboard)}|{JsonSerializer.Serialize(p.LightBar)}" : "";
            return $"{selection.Key}|{PresetProfiles.CurrentVariant}|{values}|{lighting}";
        }

        /// <summary>
        /// Fully applies a preset: the category's firmware mode, then (for a profile) the
        /// RyzenAdj commands, V-F curve or external GPU tuner profile, EC CPU power limits (AMD APU) and fans of the
        /// current cooling half, then the profile's keyboard and light bar if it sets them. Every preset apply ends here: the Presets page, the tray,
        /// the Performance button, automations and the startup restore, via the arbiter.
        /// </summary>
        public static async Task ApplyProfileAsync(string profileName, string? displayName, bool startup = false)
        {
            if (PresetProfiles.Resolve(profileName) is not { } selection)
            {
                Scripts.Misc.DiagnosticLogger.LogWarning($"[Presets] '{profileName}' names no preset; nothing applied");
                return;
            }

            // Before a boot's first preset writes anything: what the machine runs on its own.
            // The CPU's part needs its family.
            await App.PlatformIdentityDetected.ConfigureAwait(false);
            await Task.Run(SystemSettings.Current.EnsureCaptured).ConfigureAwait(false);

            LastAppliedVariant = PresetProfiles.CurrentVariant;
            LastAppliedStamp = null;
            string stamp = StampOf(selection);
            string display = string.IsNullOrEmpty(displayName) ? selection.DisplayName : displayName;
            try
            {
                await ApplySelectionAsync(selection, display, startup).ConfigureAwait(false);

                // A startup apply that left the clocks or the Curve Optimizer alone did not write
                // the whole preset: a later Apply still has those to write.
                if (!SkipsGpuClocks(startup) && !SkipsCurveOptimizer(startup))
                    LastAppliedStamp = stamp;
            }
            finally
            {
                Applied?.Invoke(null, EventArgs.Empty);
            }
        }

        private static async Task ApplySelectionAsync(PresetSelection selection, string display, bool startup)
        {
            CustomPreset? preset = PresetProfiles.SettingsFor(selection) is { } half ? WithStockPower(half, selection.Category) : null;

            // 1. The category's firmware mode: all of a Default, the base a profile overrides.
            await ApplyFirmwareModeAsync(selection.Category).ConfigureAwait(false);

            if (preset is null)
            {
                // 2. A Default's SKU limits and stock curve.
                await RyzenAdj_To_UCU.TranslateAsync(BuildCommandString(selection.Key, startup), appliedName: display, localizeAppliedName: false);
                return;
            }

            // 2-4. The profile half's CPU and GPU tuning.
            await ApplyTuningCoreAsync(preset, display, startup, preset.GpuTunerProfileId, announce: true).ConfigureAwait(false);

            // 5. The Fan Control page's curve: the firmware mode above handed the fans to the
            //    category's table, and a profile runs the page's settings instead. The curves
            //    this half names go back on the pages first.
            PresetCurves.Select(preset);
            await ApplyFanPageSettingsAsync().ConfigureAwait(false);

            // 6. The keyboard backlight and light bar the profile sets, the same on both halves.
            if (selection.Profile is { } profile)
                App.GetService<DeviceApplier>()?.ApplyPresetLighting(profile);
            // The Extra GPU power unlock is not part of a preset: its target and its rail
            // currents are its own, written by Unlock and the quick-apply buttons. A preset
            // apply leaves both alone, so the preset's TGP and the unlock's target may differ
            // — that disagreement is the design, and nothing here reconciles it.
        }

        /// <summary>
        /// Applies a profile half's CPU and GPU tuning over whatever preset runs: power and
        /// thermal limits, Curve Optimizer, GPU power and clocks (or, External, the half's tuner
        /// profile, else the running preset's), and the EC CPU limits. The firmware mode and
        /// the fans stay the running preset's. Adaptive Mode's per-game tuning ends here; it
        /// may write only some <paramref name="parts"/>, the others keeping the running preset's.
        /// </summary>
        public static Task ApplyTuningAsync(CustomPreset half, string display, TuningParts parts = TuningParts.All)
        {
            LastAppliedStamp = null;
            return ApplyTuningCoreAsync(half, display, startup: false,
                half.GpuTunerProfileId ?? GpuTunerProfileOf(PresetProfiles.RunningKey), announce: false, parts);
        }

        private static async Task ApplyTuningCoreAsync(CustomPreset preset, string display, bool startup, string? tunerProfileId, bool announce,
            TuningParts parts = TuningParts.All)
        {
            bool cpu = parts.HasFlag(TuningParts.Cpu);
            bool gpu = parts.HasFlag(TuningParts.Gpu);

            // 1b. One power state for the whole apply (AMD APU: the parts with a Curve
            // Optimizer and EC CPU limits). On battery past the envelope it carries the
            // clamped limits and the stock curve instead of the profile's CO.
            PresetPowerPlan? plan = cpu && Family.TYPE == Family.ProcessorType.Amd_Apu ? PlanFor(preset) : null;
            if (plan is { UsesStockCurve: true })
            {
                Scripts.Misc.DiagnosticLogger.LogInfo(
                    $"[Power] on battery: '{display}' asks {plan.Limits.RequestedPl1}/{plan.Limits.RequestedPl2} W, over the {plan.CpuCeiling} W envelope; applying {plan.Limits.Pl1}/{plan.Limits.Pl2} W with the system's curve instead of the profile's Curve Optimizer");
            }

            // 2. RyzenAdj / SMU / NVIDIA commands. Awaited before any EC power write: the SMU
            // would otherwise overwrite the ceiling the EC just set.
            string command = BuildTuningCommand(preset, startup, plan, parts);
            if (announce)
                await RyzenAdj_To_UCU.TranslateAsync(command, appliedName: display, localizeAppliedName: false);
            else
                await RyzenAdj_To_UCU.TranslateAsync(command);

            // 3. GPU clocks: the V-F curve (the command string carried the plain offsets), or the
            // external tuner's profile after step 4 when tuning is External. Skipped outright when the
            // startup apply is told to leave the GPU clocks alone: the curve carries the core
            // offsets and the memory offset, so writing it would defeat the option. The power
            // limit above already landed.
            bool tunerApplies = false;
            if (!gpu)
            {
                // The GPU part stays the running preset's.
            }
            else if (SkipsGpuClocks(startup))
            {
                Scripts.Misc.DiagnosticLogger.LogInfo(
                    "[Startup] GPU clocks skipped by 'Apply GPU clock offsets at startup': core clock offset, V-F curve and memory offset not applied (power limits and fans still applied)");
            }
            else if (GpuTuner.IsExternal)
            {
                tunerApplies = true;
            }
            else if (preset.VfCurveOffsets.Count > 0)
            {
                ApplyVfCurveFromPreset(preset);
            }

            // The Curve Optimizer rides the command string, which already omitted it. Say so
            // once, so a boot with "Apply CPU Curve Optimizer at startup" off does not look
            // like a silently lost undervolt.
            if (cpu && SkipsCurveOptimizer(startup))
            {
                Scripts.Misc.DiagnosticLogger.LogInfo(
                    "[Startup] CPU Curve Optimizer skipped by 'Apply CPU Curve Optimizer at startup': per-core and unified CO offsets not applied (power limits, temperatures and fans still applied)");
            }

            // 4. EC CPU power limits (AMD APU only). A Default, and a half with its power limits
            //    off, leave them to the firmware mode.
            if (plan is not null && preset.CpuPowerEnabled)
                await ApplyEcCpuLimitsAsync(plan).ConfigureAwait(false);

            // 5. The external tuner's profile, in the background. After the EC's power writes, so
            // they do not land while the tuner sets its own power cap.
            if (tunerApplies)
                GpuTuner.QueueApply(tunerProfileId, display);
        }

        /// <summary>
        /// Asserts the category's OEM mode engine the OpenRevo way (mode index + trigger +
        /// the 0x045B flag) and clears the custom power/profile enable bits, which yields CPU
        /// limits, GPU TGP and fans to the firmware's own per-mode factory table. A profile's
        /// EC writes afterwards re-arm what they override. 0x0741 bit0 stays armed
        /// everywhere: the EC only raises the AcpiTest_EventULong press echo while manual
        /// control is set, which is what keeps the Performance button live.
        /// </summary>
        public static async Task ApplyFirmwareModeAsync(PresetCategory category)
        {
            var ec = RyzenAdj_To_UCU.EcService;
            if (ec is null)
                return;

            await GpuTuner.WithdrawApplyAsync().ConfigureAwait(false);
            await ec.ApplyOemStockModeAsync(OemModeIndexFor(category)).ConfigureAwait(false);

            // The contract yields with the values (U-107): the firmware now owns the power
            // bytes, so the guardian must not "heal" earlier custom values back. A profile's
            // own EC write notes its values again.
            Services.PowerContractStore.ClearAll();
        }

        /// <summary>
        /// Writes the plan's CPU PL1/PL2 pair to the EC, clamped to the battery envelope on DC
        /// (measured 2026-11-02, CPU + GPU loaded: Intel 30-40 W CPU / 35 W GPU, AMD 30-40 W
        /// CPU / 40 W GPU). On DC the firmware owns the limits and a request above its
        /// ceiling is refused or penalised (160 W asked -> 30 W actual), so the pair is
        /// clamped to the measured envelope and the toast says so.
        ///
        /// The line is read again first: the GPU step before this one can take seconds. If it
        /// went to battery since the CO was written for AC, the clamp applies, and the stock
        /// curve goes out before it: the profile's deep CO must never run under the clamp.
        /// </summary>
        internal static async Task ApplyEcCpuLimitsAsync(PresetPowerPlan applied)
        {
            var ec = RyzenAdj_To_UCU.EcService;
            if (ec is null)
                return;

            PresetPowerPlan plan = applied.Recheck(liveOnBattery: PowerSource.IsOnBattery());
            if (applied.MustResetCurveFor(plan))
            {
                Scripts.Misc.DiagnosticLogger.LogWarning(
                    $"[Power] the line went to battery during the apply (CO written for AC): writing the stock curve and {plan.Limits.Pl1}/{plan.Limits.Pl2} W before the EC limits");
                await RyzenAdj_To_UCU.TranslateAsync(BuildBatteryFallbackCommand(plan, CpuTopologyReader.Read())).ConfigureAwait(false);
            }

            UCU.Core.Power.BatteryPowerPolicy.Envelope envelope =
                UCU.Core.Power.BatteryPowerPolicy.EnvelopeFor(Family.TYPE == Family.ProcessorType.Intel);
            UCU.Core.Power.BatteryPowerPolicy.Verdict verdict = plan.Limits;

            if (verdict.Clamped)
            {
                Scripts.Misc.DiagnosticLogger.LogInfo(
                    $"[Power] battery envelope: CPU limits clamped {verdict.RequestedPl1}/{verdict.RequestedPl2} W -> {verdict.Pl1}/{verdict.Pl2} W");
                Scripts.Misc.ToastNotification.ShowToastNotification(
                    Services.LocalizationService.Get("Power limits"),
                    Services.LocalizationService.Format(
                        "On battery, power is limited to the platform envelope (CPU {0} W, GPU {1} W).",
                        verdict.Pl1, envelope.GpuWatts));
            }

            await ec.ApplyCpuPowerLimitsAsync(verdict.Pl1, verdict.Pl2).ConfigureAwait(false);

            // The contract note (U-107): the watts pair this preset established is what the
            // guardian re-applies if the EC reports it changed.
            Services.PowerContractStore.NoteCpuApplied(verdict.Pl1, verdict.Pl2);
        }

        /// <summary>
        /// True when a startup apply must leave the GPU clock offsets alone: the user
        /// unchecked "Apply GPU clock offsets at startup". The power limit and every
        /// other preset value (EC limits, fans, activation) still apply; only the core
        /// offset, the V-F curve and the memory offset are skipped. A manual apply
        /// passes startup=false and ignores the setting.
        /// </summary>
        private static bool SkipsGpuClocks(bool startup) =>
            startup && !Settings.Default.ApplyGpuClocksOnStartup;

        /// <summary>
        /// True when a startup apply must leave the CPU Curve Optimizer alone: the user
        /// unchecked "Apply CPU Curve Optimizer at startup". The power limits, the thermal
        /// limits, the Intel PL path, the EC limits and the fans still apply; only the
        /// --set-coall / --set-coper / --set-coper-batch writes are skipped. A zero offset
        /// is a real value that resets the curve, so the tokens are omitted, never zeroed.
        /// A manual apply passes startup=false and ignores the setting.
        /// </summary>
        private static bool SkipsCurveOptimizer(bool startup) =>
            startup && !Settings.Default.ApplyCpuCurveOptimizerOnStartup;

        private static void ApplyVfCurveFromPreset(CustomPreset preset)
        {
            var offsets = preset.VfCurveOffsets;
            if (offsets.Count == 0)
                return;

            // The power limit goes on both sides of the curve write: the driver may check
            // the EC ceiling while it applies the offsets and re-negotiate afterwards.
            (int totalWatts, int dbOffset) = GpuPowerFor(preset);
            NvTuning.SetPowerLimit(totalWatts, dbOffset);

            int result = NvTuning.ApplyVfCurveOffsets_ClockBoostTable(
                offsets, GpuTuner.OwnsClocks ? (int)preset.GpuMemOffset : 0);
            Debug.WriteLine($"[PresetProfileApplier] V-F curve applied from preset: {(result > 0 ? "OK" : "failed")}");

            NvTuning.SetPowerLimit(totalWatts, dbOffset);
        }

        /// <summary>
        /// The GPU power a preset asks for, as the total and its Dynamic Boost share.
        /// Power Boost mode has no Dynamic Boost, so there the share folds into the TGP:
        /// a profile keeps one TGP and one boost offset for both modes. The fold stops at
        /// <paramref name="maxWatts"/>, the most the driver accepts in that mode.
        /// </summary>
        internal static (int TotalWatts, int DbOffset) GpuPowerFor(CustomPreset preset, bool powerBoostMode, int maxWatts)
        {
            int dbOffset = preset.GpuDynamicBoost ? (int)preset.GpuDbOffset : 0;
            int totalWatts = (int)preset.GpuTgp + dbOffset;
            return powerBoostMode
                ? (Math.Max((int)preset.GpuTgp, Math.Min(totalWatts, maxWatts)), 0)
                : (totalWatts, dbOffset);
        }

        private static (int TotalWatts, int DbOffset) GpuPowerFor(CustomPreset preset) =>
            GpuPowerFor(preset, Settings.Default.EnablePowerBoostMode, NvTuning.MaxPowerLimitWatts);

        /// <summary>
        /// Builds RyzenAdj command parts from a CustomPreset object.
        /// </summary>
        private static void BuildCustomCommandFromPreset(List<string> parts, CustomPreset preset, bool skipGpuPower, bool skipClocks = false, bool skipCo = false, PresetPowerPlan? plan = null,
            bool skipCpu = false, bool skipFrequency = false)
        {
            // The window is the Windows power plan's, whatever the processor.
            if (!skipFrequency)
            {
                parts.Add(CpuFrequencyCap(preset.CpuFrequencyEnabled ? preset.CpuMaxFrequencyMhz : 0));
                parts.Add(CpuFrequencyFloor(preset.CpuFrequencyEnabled ? preset.CpuMinFrequencyMhz : 0));
            }

            if (skipCpu)
            {
                // The CPU part stays the running preset's.
            }
            else if (Family.TYPE == Family.ProcessorType.Amd_Apu)
            {
                // The plan's limits are the profile's, clamped on battery past the envelope.
                int slowLimit = (plan?.Limits.Pl1 ?? (int)preset.CpuSustained) * 1000;
                int fastLimit = (plan?.Limits.Pl2 ?? (int)preset.CpuBoost) * 1000;
                int tjMax = (int)preset.CpuTjMax;

                int limitsAt = parts.Count;
                parts.Add($"--slow-limit={slowLimit}");
                parts.Add($"--fast-limit={fastLimit}");
                parts.Add($"--tctl-temp={tjMax}");
                parts.Add($"--cHTC-temp={tjMax}");

                int curveAt = parts.Count;
                if (plan is { UsesStockCurve: true })
                    AppendSystemCurve(parts, CpuTopologyReader.Read()); // never skipped: the safer curve
                else
                    AppendCoCommands(parts, preset, CpuTopologyReader.Read(), skipCo);

                if (plan is { OnBattery: true })
                    MoveCurveAheadOfLimits(parts, limitsAt, curveAt);
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                // No voltage control on Intel — undervolt removed
                parts.Add($"--intel-pl={preset.IntelPl1:F0},{preset.IntelPl2:F0}");
            }
            else
            {
                Scripts.Misc.DiagnosticLogger.LogWarning(
                    $"[Presets] CPU part skipped: processor family is {Family.TYPE}, so the profile's power limits and Curve Optimizer were not sent");
            }

            if (!skipGpuPower && !string.IsNullOrEmpty(NvTuning.GetGpuName()))
            {
                (int totalWatts, int dbOffset) = GpuPowerFor(preset);
                bool clocks = GpuTuner.OwnsClocks;
                int core = clocks ? (int)preset.GpuCoreOffset : 0;
                int mem = clocks ? (int)preset.GpuMemOffset : 0;
                parts.Add(skipClocks
                    ? $"--NVIDIA-Power={totalWatts}-{dbOffset}"
                    : $"--NVIDIA-Clocks=0-{core}-{mem}-{totalWatts}-{dbOffset}");
            }
        }

        /// <summary>The CPU frequency cap command; 0 is the system's own.</summary>
        private static string CpuFrequencyCap(int megahertz) =>
            $"--{Scripts.RyzenAdj_To_UCU.CpuFrequencyCapCommand}={Math.Max(0, megahertz)}";

        /// <summary>The CPU frequency floor command; 0 is the system's own.</summary>
        private static string CpuFrequencyFloor(int megahertz) =>
            $"--{Scripts.RyzenAdj_To_UCU.CpuFrequencyFloorCommand}={Math.Max(0, megahertz)}";

        private static void BuildSkuProfileCommand(PresetCategory category, List<string> parts, bool skipClocks = false)
        {
            (int cpuPl1, int cpuPl2) = StockCpuLimits(category);
            if (Family.TYPE == Family.ProcessorType.Amd_Apu)
            {
                int slowLimit = cpuPl1 * 1000;
                int fastLimit = cpuPl2 * 1000;

                parts.Add($"--slow-limit={slowLimit}");
                parts.Add($"--fast-limit={fastLimit}");
                parts.Add($"--tctl-temp={StockTjMax}");
                parts.Add($"--cHTC-temp={StockTjMax}");
                parts.Add(CpuFrequencyCap(0)); // a profile's cap and floor must not outlive it, like its curve
                parts.Add(CpuFrequencyFloor(0));

                AppendSystemCurve(parts, CpuTopologyReader.Read());
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                parts.Add($"--intel-pl={cpuPl1},{cpuPl2}");
            }

            // NVIDIA GPU power: stock presets yield GPU power to the firmware's
            // per-mode factory table (OpenRevo's approach), so only the clock
            // fields are emitted and no cTGP/DB write happens.
            if (!skipClocks && !string.IsNullOrEmpty(NvTuning.GetGpuName()))
            {
                parts.Add("--NVIDIA-Clocks=0-0-0");
            }
        }

        /// <summary>
        /// Appends the Curve Optimizer command(s) for the preset's mode. Split out from
        /// BuildCustomCommandFromPreset so the topology is a parameter: the tests drive the
        /// 2x8 / 1x8 / 12-core cases with synthetic layouts instead of the machine's.
        ///
        /// Per-core and per-CCD write one command per core the topology reports, so a
        /// BIOS-disabled CCD contributes no writes and no core keeps a value from an earlier
        /// preset. Unified stays one package-wide command.
        ///
        /// <paramref name="skip"/> is the startup gate: true emits nothing, which is how the
        /// Curve Optimizer is left alone (a 0 offset would reset the curve).
        /// </summary>
        /// <summary>
        /// A Default runs the system's own curve, so it writes every core's Curve Optimizer back to
        /// <see cref="SystemCurve"/>: the SMU keeps the last offsets it was given, and a profile's
        /// undervolt must not outlive it. One tuned at 125 W (-40/-25) crashed the machine under Office's 45 W on
        /// 2026-12-10, when a Default left it in place. Never skipped, not even by the startup
        /// switch: the curve this machine boots with can only be the safer one.
        /// </summary>
        internal static void AppendSystemCurve(List<string> parts, CpuTopology topology) =>
            AppendCoCommands(parts, new CustomPreset { CpuCoMode = CpuCoMode.System }, topology);

        /// <summary>
        /// Moves the Curve Optimizer tokens (from <paramref name="curveAt"/> to the end) ahead of
        /// the limit tokens that start at <paramref name="limitsAt"/>. The translator runs the
        /// tokens in order, and on battery the power usually drops: writing the new, usually
        /// shallower curve first keeps an AC preset's deep CO from running for the ~100 ms of
        /// SMU writes under the lower limit.
        /// </summary>
        internal static void MoveCurveAheadOfLimits(List<string> parts, int limitsAt, int curveAt)
        {
            ArgumentNullException.ThrowIfNull(parts);
            if (limitsAt < 0 || curveAt <= limitsAt || curveAt >= parts.Count)
                return;

            List<string> curve = parts.GetRange(curveAt, parts.Count - curveAt);
            parts.RemoveRange(curveAt, curve.Count);
            parts.InsertRange(limitsAt, curve);
        }

        /// <summary>
        /// What an apply writes when the line went to battery after its CO went out for AC:
        /// the system's curve first, then the plan's clamped SMU limits, so the profile's CO is
        /// gone before any power limit drops. The EC limits follow separately.
        /// </summary>
        internal static string BuildBatteryFallbackCommand(PresetPowerPlan plan, CpuTopology topology)
        {
            ArgumentNullException.ThrowIfNull(plan);
            var parts = new List<string>();
            AppendSystemCurve(parts, topology);
            parts.Add($"--slow-limit={plan.Limits.Pl1 * 1000}");
            parts.Add($"--fast-limit={plan.Limits.Pl2 * 1000}");
            return string.Join(" ", parts) + " ";
        }

        internal static void AppendCoCommands(List<string> parts, CustomPreset preset, CpuTopology topology, bool skip = false)
        {
            ArgumentNullException.ThrowIfNull(parts);
            ArgumentNullException.ThrowIfNull(preset);
            ArgumentNullException.ThrowIfNull(topology);

            if (skip)
                return;

            if (preset.CpuCoMode == CpuCoMode.Unified)
            {
                parts.Add($"--set-coall={EncodeCoAll(CustomPreset.ClampCo((int)preset.CpuCoUnifiedValue))}");
                return;
            }

            bool system = preset.CpuCoMode == CpuCoMode.System;
            int ccd0 = system ? 0 : CustomPreset.ClampCo((int)preset.CpuCoCcd0);
            int ccd1 = system ? 0 : CustomPreset.ClampCo((int)preset.CpuCoCcd1);

            if (topology.CoreCount == 0)
            {
                // Cannot describe this CPU: keep the proven 2 x 8 shape rather than skip CO.
                for (int ccd = 0; ccd < 2; ccd++)
                {
                    int offset = ccd == 0 ? ccd0 : ccd1;
                    for (int core = 0; core < 8; core++)
                        parts.Add($"--set-coper={BuildCoperArg(ccd, core, offset)}");
                }

                return;
            }

            int[]? perCore = system ? SystemCurve.Offsets(topology)
                : preset.CpuCoMode == CpuCoMode.PerCore ? preset.BuildPerCoreMap(topology)
                : null;

            var values = new List<uint>(topology.CoreCount);
            foreach (CpuCore core in topology.Cores)
            {
                int offset = perCore is not null
                    ? perCore[core.Index]
                    : (core.CcdIndex == 0 ? ccd0 : ccd1);

                values.Add(BuildCoperArg(core.CcdIndex, core.IndexInCcd, offset));
            }

            // One token for the whole map: the translator hands it to the engine's batch verb,
            // so the apply is a single queue item (and a single 50 ms pacing cost) instead of
            // one pipe round trip per core.
            if (values.Count == 1)
                parts.Add($"--set-coper={values[0]}");
            else if (values.Count > 1)
                parts.Add($"--set-coper-batch={string.Join(",", values)}");
        }

        /// <summary>
        /// Encodes a per-core Curve Optimizer argument (Renoir+/AM5 format).
        /// Layout: ((ccd << 8) | core) << 20 | offset20
        /// offset20: 20-bit biased — negative = 0x100000 - |offset|
        /// </summary>
        internal static uint BuildCoperArg(int ccd, int core, int offset)
        {
            int magnitude = Math.Min(Math.Abs(offset), 0xFFFFF);
            uint encoded20 = offset < 0
                ? (uint)((0x100000 - magnitude) & 0xFFFFF)
                : (uint)(magnitude & 0xFFFFF);
            uint prefix = (uint)(((ccd << 8) | (core & 7)) << 20);
            return prefix | encoded20;
        }

        /// <summary>
        /// Encodes the package-wide Curve Optimizer argument (--set-coall).
        /// 24-bit biased: negative = 0x1000000 - |offset|.
        /// </summary>
        private static uint EncodeCoAll(int offset) =>
            offset < 0 ? (uint)(0x1000000 - Math.Abs(offset)) : (uint)offset;

        /// <summary>How a preset key is named in the UI: "Gaming (Default)", "Turbo (Max)"; an unknown key as-is.</summary>
        public static string DisplayName(string profileName) =>
            PresetProfiles.Resolve(profileName)?.DisplayName ?? profileName;

        #region The Fan Control page's settings

        /// <summary>
        /// Puts the Fan Control page's fan profile for the cooling attached now (Air or Water)
        /// on the fans. A preset only names a curve of that page, so a profile apply does this after its
        /// firmware mode took the fans over, and a cooler change re-applies the preset and
        /// with it the other fan profile. A profile with Smart Fan Mode on runs its control
        /// loop instead of a fixed curve; one with it off stops a loop the other left running.
        /// </summary>
        public static async Task ApplyFanPageSettingsAsync(IFanCapability? fan = null)
        {
            if ((fan ?? RyzenAdj_To_UCU.FanService) is not { } ec)
                return;

            FanControlSettings settings = FanControlSettingsService.Load();
            (EcFanCurve cpuCurve, EcFanCurve gpuCurve, int[] cpuTemps, int[] gpuTemps) = settings.ActiveCurves();

            if (settings.EcSmartFanMode)
            {
                EcSmartFanControl.GetOrCreate(ec, new FlydigiTemperatureProvider(), settings, cpuCurve, cpuTemps).Start();
                Scripts.Misc.DiagnosticLogger.LogInfo($"[Fan] {settings.Cooling} fan profile: Smart Fan Mode running");
                return;
            }

            EcSmartFanControl.ClearInstance();

            try
            {
                await ec.ApplyCurveAsync(cpuCurve.ToCurveDto(), gpuCurve.ToCurveDto(), cpuTemps, gpuTemps).ConfigureAwait(false);
                Scripts.Misc.DiagnosticLogger.LogInfo(
                    $"[Fan] {settings.Cooling} fan profile applied: {(settings.UnifiedMode ? settings.UnifiedPreset : $"CPU {settings.CpuPreset}, GPU {settings.GpuPreset}")}");
            }
            catch (Exception ex)
            {
                Scripts.Misc.DiagnosticLogger.LogWarning($"[Fan] {settings.Cooling} fan profile apply failed: {ex.Message}");
            }
        }

        #endregion
    }
}
