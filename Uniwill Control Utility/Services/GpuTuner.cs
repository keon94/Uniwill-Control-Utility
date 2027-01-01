using System;
using System.Threading;
using System.Threading.Tasks;
using UCU.Contracts;
using UCU.Contracts.Capabilities;
using UCU.GpuTuners;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.GPUs.NVIDIA;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Who tunes the GPU. Settings names the external GPU tuner, or None; the Presets page
    /// switches between App-based (UCU's own clocks, curve, TGP and Dynamic Boost) and
    /// External. While an installed external tuner is in use, a preset applies the tuner
    /// profile its cooling half names and UCU writes nothing to the GPU itself (every
    /// <c>NvTuning</c> writer checks <see cref="IsExternal"/>). Nothing here knows which tool
    /// is behind <see cref="IExternalGpuTuner"/>.
    /// </summary>
    public static class GpuTuner
    {
        /// <summary>The tuner the earlier "Control GPU with mVolt+" switch stood for.</summary>
        private const string LegacyMVoltId = "mvolt";

        private static readonly NewestJob PendingApply = new();

        /// <summary>The engine, which knows when the laptop's power budget has settled. Set at startup.</summary>
        internal static IGpuTuningCapability? Engine { get; set; }

        /// <summary>The external tuner chosen in Settings, installed or not; null for None.</summary>
        public static IExternalGpuTuner? ExternalChoice => ExternalGpuTuners.Find(ChosenId);

        /// <summary>Whether External can be switched on: a tuner is chosen and installed.</summary>
        public static bool ExternalAvailable => ExternalChoice is { IsInstalled: true };

        /// <summary>The external tuner that owns the GPU now; null when App-based.</summary>
        public static IExternalGpuTuner? External => UsesExternal && ExternalAvailable ? ExternalChoice : null;

        public static bool IsExternal => External is not null;

        /// <summary>
        /// Whether UCU writes the GPU clocks (core and memory offsets, the V-F curve): always
        /// while App-based. External hands them, with the power, to the tool.
        /// </summary>
        public static bool OwnsClocks => !IsExternal;

        /// <summary>Raised after either choice changes, so every page showing GPU controls can follow.</summary>
        public static event EventHandler? Changed;

        /// <summary>Settings' "External GPU Tuner": the tool External means, or null for None.</summary>
        public static void ChooseExternal(IExternalGpuTuner? tuner)
        {
            FoldLegacySwitch();
            string id = tuner?.Id ?? "";
            if (string.Equals(ChosenId, id, StringComparison.OrdinalIgnoreCase))
                return;

            Settings.Default.ExternalGpuTuner = id;
            Settings.Default.ExternalGpuTunerSystemProfile = ""; // the other tool's
            if (tuner is null)
                Settings.Default.UseExternalGpuTuner = false; // nothing left to be External
            Save($"external GPU tuner: {tuner?.DisplayName ?? "None"}");
        }

        /// <summary>The Presets page's switch: App-based (false) or External (true).</summary>
        public static void UseExternal(bool external)
        {
            FoldLegacySwitch();
            if (UsesExternal == external)
                return;

            Settings.Default.UseExternalGpuTuner = external;
            Save($"GPU tuning: {(external ? $"External ({ExternalChoice?.DisplayName})" : "App-based")}");
        }

        /// <summary>
        /// The chosen tuner's profile that stands for the system's own GPU settings: a preset that
        /// names none, and every Default, applies it. Null while none is chosen in Settings. UCU
        /// can't write the GPU's stock values itself: while External, the tool owns the GPU.
        /// </summary>
        public static string? SystemProfileId =>
            Settings.Default.ExternalGpuTunerSystemProfile is { Length: > 0 } id ? id : null;

        public static void ChooseSystemProfile(string? profileId)
        {
            if (SystemProfileId == profileId)
                return;

            Settings.Default.ExternalGpuTunerSystemProfile = profileId ?? "";
            Save($"system GPU profile: {profileId ?? "None"}");
        }

        /// <summary>Applies the system's profile for a Default. A tuner without profiles has none.</summary>
        public static void QueueSystemProfile(string presetName)
        {
            if (External is { SupportsProfiles: true })
                QueueApply(null, presetName);
        }

        /// <summary>
        /// Applies the profile <paramref name="profileId"/> names through the external tuner, else
        /// <see cref="SystemProfileId"/>, in the background, once the laptop's power budget has
        /// settled. It replaces an apply still waiting. A tuner with profiles given neither leaves
        /// the GPU as it is; every outcome is logged.
        /// </summary>
        public static void QueueApply(string? profileId, string presetName)
        {
            if (External is not { } tuner)
                return;

            if (string.IsNullOrEmpty(profileId))
                profileId = SystemProfileId;

            if (tuner.SupportsProfiles && profileId is null)
            {
                _ = PendingApply.WithdrawAsync();
                DiagnosticLogger.LogInfo($"[{tuner.DisplayName}] {presetName} names no profile, and Settings has none for the system's; the GPU is left as it is");
                return;
            }

            PendingApply.Start(ct => ApplyWhenSettledAsync(tuner, tuner.SupportsProfiles ? profileId : null, presetName, ct));
        }

        /// <summary>
        /// Drops an apply that still waits, and lets a running one finish. Call it before
        /// writing the EC's power mode: that moves the budget the tuner is working on.
        /// </summary>
        public static Task WithdrawApplyAsync() => PendingApply.WithdrawAsync();

        private static async Task ApplyWhenSettledAsync(IExternalGpuTuner tuner, string? profileId, string presetName, CancellationToken ct)
        {
            string? unsettled = await WhyUnsettledAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (External?.Id != tuner.Id)
                return; // switched to App-based, or to another tool, meanwhile

            // No token from here on: a tuner stopped halfway leaves the GPU half set.
            GpuTunerApplyResult result = unsettled is null
                ? await tuner.ApplyAsync(profileId).ConfigureAwait(false)
                : new GpuTunerApplyResult(GpuTunerApplyStatus.Failed, unsettled);
            await ReportAsync(tuner, presetName, result).ConfigureAwait(false);
        }

        /// <summary>
        /// Waits for the power budget to settle; null when it did, else why the tuner must not
        /// run. Without an engine nothing writes the power mode, so there is nothing to wait for.
        /// </summary>
        private static async Task<string?> WhyUnsettledAsync(CancellationToken ct)
        {
            if (Engine is not { } engine)
                return null;

            try
            {
                PowerSettleDto settle = await engine.WaitPowerSettledAsync(ct).ConfigureAwait(false);
                return settle.Settled ? null : settle.Reason;
            }
            catch (EngineException ex) when (ex.Code is EngineErrorCode.HardwareUnavailable or EngineErrorCode.UnsupportedVerb)
            {
                DiagnosticLogger.LogInfo($"[GpuTuner] applying without a settle check: {ex.Message}");
                return null;
            }
            catch (EngineException ex)
            {
                return ex.Message;
            }
        }

        internal static async Task ReportAsync(IExternalGpuTuner tuner, string presetName, GpuTunerApplyResult result)
        {
            string tag = $"[{tuner.DisplayName}]";
            if (result.Succeeded)
            {
                DiagnosticLogger.LogInfo($"{tag} {presetName}: applied '{result.Detail}'");
                PresetApplyReport.Clear(PresetPart.Gpu);
                return;
            }

            if (await GpuPowerSaving.IsDgpuOffAsync().ConfigureAwait(false))
            {
                DiagnosticLogger.LogInfo($"{tag} {presetName}: the NVIDIA GPU is turned off, so it gets no profile");
                return;
            }

            // The preset itself applied, so its own toast says so; without this one a GPU left
            // untuned was visible only in the log (2026-12-14: every apply failed for a day).
            DiagnosticLogger.LogWarning($"{tag} {presetName}: not applied ({result.Detail}); the GPU is left as it is");
            PresetApplyReport.Fail(PresetPart.Gpu, $"{tuner.DisplayName}: {result.Detail}");
            ToastNotification.ShowToastNotification(
                LocalizationService.Format("{0} profile not applied", tuner.DisplayName),
                result.Detail,
                accent: tuner.DisplayName);
        }

        // A settings file from before these two settings existed has only the mVolt+ switch:
        // it reads as "mVolt+, External", and is rewritten that way on the first change.
        private static bool UsesExternal => Settings.Default.UseExternalGpuTuner || Settings.Default.ControlGpuWithMVolt;

        private static string ChosenId =>
            Settings.Default.ExternalGpuTuner is { Length: > 0 } id ? id
            : Settings.Default.ControlGpuWithMVolt ? LegacyMVoltId
            : "";

        private static void FoldLegacySwitch()
        {
            if (!Settings.Default.ControlGpuWithMVolt)
                return;

            Settings.Default.ExternalGpuTuner = ChosenId;
            Settings.Default.UseExternalGpuTuner = true;
            Settings.Default.ControlGpuWithMVolt = false;
        }

        private static void Save(string what)
        {
            Settings.Default.Save();
            DiagnosticLogger.LogInfo($"[GpuTuner] {what}");
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }
}
