using System;
using System.Threading.Tasks;
using UCU.Contracts.Capabilities;
using UCU.Contracts;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The fans of a preset: the curve its half names, through the Fan Control page, or else the
    /// firmware's own table, which is what runs them when the machine starts. A curve applied by
    /// hand or by a game runs until the next preset apply.
    /// </summary>
    public static class PresetFans
    {
        private static bool _onFirmware;

        /// <summary>The firmware runs the fans now, so the Fan Control page's settings are not in use.</summary>
        public static bool OnFirmware
        {
            get => _onFirmware;
            private set
            {
                if (_onFirmware == value)
                    return;
                _onFirmware = value;
                OnFirmwareChanged?.Invoke(null, EventArgs.Empty);
            }
        }

        /// <summary>Raised on the applying thread.</summary>
        public static event EventHandler? OnFirmwareChanged;

        /// <summary>
        /// Whether applying this preset hands the fans to the firmware: a Default, or a half that
        /// names no fan curve or one deleted since. The page's settings must not reach the fans then.
        /// </summary>
        public static bool FirmwareRunsUnder(string? presetKey) =>
            PresetProfiles.Resolve(presetKey) is { } preset && CurveOf(PresetProfiles.SettingsFor(preset)) is null;

        /// <summary>The fan curve <paramref name="half"/> runs; null for the firmware's table.</summary>
        public static string? CurveOf(CustomPreset? half) =>
            half?.FanCurveProfile is { } name && FanControlSettingsService.Load().HasCurve(name) ? name : null;

        /// <summary>
        /// Puts the fans of a preset's half (null for a Default) in place. The half's curve is
        /// already selected on the page (<see cref="PresetCurves.Select(CustomPreset)"/>).
        /// </summary>
        public static Task ApplyAsync(CustomPreset? half, IFanCapability? fan = null)
        {
            if (App.GetService<DeviceApplier>()?.IsEcFanOverridden == true)
                return Task.CompletedTask; // a game's own fans stay

            if (!ThisLaptop.Supports(LaptopFeatures.FanCurves))
                return Task.CompletedTask;

            return CurveOf(half) is null ? HandToFirmwareAsync(fan) : PresetProfileApplier.ApplyFanPageSettingsAsync(fan);
        }

        /// <summary>Hands the fans to the firmware's table for the performance mode that is on.</summary>
        public static async Task HandToFirmwareAsync(IFanCapability? fan = null)
        {
            if ((fan ?? RyzenAdj_To_UCU.FanService) is not { } ec)
                return;

            EcSmartFanControl.ClearInstance();
            try
            {
                await ec.RestoreAutoControlAsync().ConfigureAwait(false);
                OnFirmware = true;
                DiagnosticLogger.LogInfo("[Fan] handed to the firmware");
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning($"[Fan] could not be handed to the firmware: {ex.Message}");
                PresetApplyReport.Fail(PresetPart.Fans, ex.Message);
            }
        }

        /// <summary>A curve or the Smart Fan loop runs the fans from here on.</summary>
        public static void NoteCurveRuns() => OnFirmware = false;
    }
}
