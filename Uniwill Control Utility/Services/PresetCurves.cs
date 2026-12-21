using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Puts the curves a preset names back on the Fan Control and Hydro UI pages. Every preset
    /// apply does this, so a curve picked on those pages runs until the next one. A half that
    /// names none, or one deleted since, leaves the page as it is.
    /// </summary>
    public static class PresetCurves
    {
        /// <summary>Selects the curves of the half <paramref name="presetKey"/> applies now.</summary>
        public static void Select(string? presetKey)
        {
            if (PresetProfiles.Resolve(presetKey) is { } selection && PresetProfiles.SettingsFor(selection) is { } half)
                Select(half);
        }

        public static void Select(CustomPreset half)
        {
            if (half.FanCurveProfile is { } fanCurve)
                SelectFanCurve(fanCurve);
            if (half.CoolingCurveProfile is { } coolingCurve)
                SelectCoolingCurve(coolingCurve);
        }

        private static void SelectFanCurve(string name)
        {
            // A game's own fans: the page's settings are put back when it ends, then this runs.
            if (App.GetService<DeviceApplier>()?.IsEcFanOverridden == true)
                return;

            FanControlSettings settings = FanControlSettingsService.Load();
            if (SelectFanCurve(settings, name))
                FanControlSettingsService.Save(settings);
        }

        /// <summary>Runs one curve on both fans. False when that changes nothing or the curve is gone.</summary>
        internal static bool SelectFanCurve(FanControlSettings settings, string name)
        {
            if (!settings.HasCurve(name))
            {
                DiagnosticLogger.LogInfo($"[Presets] fan curve '{name}' no longer exists; the Fan Control page keeps its own");
                return false;
            }

            if (settings.UnifiedMode && settings.UnifiedPreset == name)
                return false;

            settings.UnifiedMode = true;
            settings.UnifiedPreset = name;
            return true;
        }

        private static void SelectCoolingCurve(string name)
        {
            if (App.GetService<HydroUIService>() is not { } cooler)
                return;

            // The curve only runs in Smart Mode, unless a game holds the pump at a fixed speed.
            bool runIt = App.GetService<DeviceApplier>()?.IsWatercoolerOverridden != true;
            WaterCoolerSettings settings = cooler.GetSettings();
            if (SelectCoolingCurve(settings, name, runIt))
            {
                cooler.SaveSettings();
                DiagnosticLogger.LogInfo($"[Presets] cooling curve selected: {name}");
            }

            if (settings.SmartModeEnabled && cooler.IsConnected)
                cooler.StartSmartMode();
        }

        /// <summary>
        /// Selects the pump's curve and, with <paramref name="turnSmartModeOn"/>, the mode it runs
        /// in. False when that changes nothing or the curve is gone.
        /// </summary>
        internal static bool SelectCoolingCurve(WaterCoolerSettings settings, string name, bool turnSmartModeOn)
        {
            if (!settings.HasSmartModeCurve(name))
            {
                DiagnosticLogger.LogInfo($"[Presets] cooling curve '{name}' no longer exists; the Hydro UI page keeps its own");
                return false;
            }

            bool smartMode = settings.SmartModeEnabled || turnSmartModeOn;
            if (settings.SmartModeCurveProfile == name && settings.SmartModeEnabled == smartMode)
                return false;

            settings.SelectSmartModeCurve(name);
            settings.SmartModeEnabled = smartMode;
            return true;
        }
    }
}