using System;
using System.Threading.Tasks;
using UCU.GpuTuners;
using Uniwill_Control_Utility.Properties;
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
        /// Applies the profile <paramref name="profileId"/> names through the external tuner, in
        /// the background: the preset's CPU limits and fans do not wait for it. It replaces an
        /// apply that has not started yet. A tuner with profiles given none leaves the GPU as it
        /// is; every outcome is logged.
        /// </summary>
        public static void QueueApply(string? profileId, string presetName)
        {
            if (External is not { } tuner)
                return;

            if (tuner.SupportsProfiles && string.IsNullOrEmpty(profileId))
            {
                _ = PendingApply.WithdrawAsync();
                DiagnosticLogger.LogInfo($"[{tuner.DisplayName}] {presetName} names no profile; the GPU is left as it is");
                return;
            }

            PendingApply.Start(() => ApplyAsync(tuner, tuner.SupportsProfiles ? profileId : null, presetName));
        }

        /// <summary>
        /// Drops an apply that has not started, and lets a running one finish. Call it before
        /// writing the EC's power mode, which must not change under a running tuner.
        /// </summary>
        public static Task WithdrawApplyAsync() => PendingApply.WithdrawAsync();

        private static async Task ApplyAsync(IExternalGpuTuner tuner, string? profileId, string presetName)
        {
            GpuTunerApplyResult result = await tuner.ApplyAsync(profileId).ConfigureAwait(false);

            string tag = $"[{tuner.DisplayName}]";
            if (result.Succeeded)
            {
                DiagnosticLogger.LogInfo($"{tag} {presetName}: applied '{result.Detail}'");
                return;
            }

            // The preset itself applied, so its own toast says so; without this one a GPU left
            // untuned was visible only in the log (2026-12-14: every apply failed for a day).
            DiagnosticLogger.LogWarning($"{tag} {presetName}: not applied ({result.Detail}); the GPU is left as it is");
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
