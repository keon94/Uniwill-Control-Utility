using System;
using System.Linq;
using System.Threading.Tasks;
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
        /// <summary>The user's own selections, noted while a game's preset runs.</summary>
        private sealed record PageCurves(FanControlSettings Air, FanControlSettings Water, bool SmartMode, string? PumpCurve);

        private static PageCurves? _userPages;

        /// <summary>A fan curve of one cooling was renamed (cooling, old name, new name).</summary>
        public static event Action<CoolingVariant, string, string>? FanCurveRenamed;

        /// <summary>A pump curve was renamed (old name, new name).</summary>
        public static event Action<string, string>? CoolingCurveRenamed;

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

        /// <summary>Carries a rename on the Fan Control page over to everything that names the curve.</summary>
        public static void RenameFanCurve(CoolingVariant cooling, string from, string to)
        {
            if (_userPages is { } user)
                (cooling == CoolingVariant.Water ? user.Water : user.Air).RenameCustomCurve(from, to);

            FanCurveRenamed?.Invoke(cooling, from, to);
            UpdateHalves(cooling, half => half.FanCurveProfile == from, half => half.FanCurveProfile = to);
        }

        /// <summary>The same for a curve of the Hydro UI page, which only Water halves name.</summary>
        public static void RenameCoolingCurve(string from, string to)
        {
            if (_userPages is { } user && user.PumpCurve == from)
                _userPages = user with { PumpCurve = to };

            CoolingCurveRenamed?.Invoke(from, to);
            UpdateHalves(CoolingVariant.Water, half => half.CoolingCurveProfile == from, half => half.CoolingCurveProfile = to);
        }

        private static void UpdateHalves(CoolingVariant cooling, Func<CustomPreset, bool> namesIt, Action<CustomPreset> rename)
        {
            CustomPreset[] halves = PresetProfiles.Catalog.Profiles.Select(p => p.For(cooling)).Where(namesIt).ToArray();
            if (halves.Length == 0)
                return;

            foreach (CustomPreset half in halves)
                rename(half);
            PresetProfiles.Save(PresetProfiles.Catalog.Profiles);
        }

        /// <summary>
        /// Notes what the pages run before a game's preset puts its curves there. A second
        /// game's preset keeps the first note: that is still the user's own.
        /// </summary>
        public static void RememberPages()
        {
            WaterCoolerSettings? pump = App.GetService<HydroUIService>()?.GetSettings();
            _userPages ??= new PageCurves(
                FanControlSettingsService.Load(CoolingVariant.Air),
                FanControlSettingsService.Load(CoolingVariant.Water),
                pump?.SmartModeEnabled == true,
                pump?.SmartModeCurveProfile);
        }

        /// <summary>Puts the user's own selections back on the pages once no game's preset runs.</summary>
        public static void RestorePages()
        {
            if (_userPages is not { } user)
                return;

            _userPages = null;
            foreach (FanControlSettings before in new[] { user.Air, user.Water })
            {
                FanControlSettings now = FanControlSettingsService.Load(before.Cooling);
                if (RestoreFanCurve(now, before))
                    FanControlSettingsService.Save(now);
            }

            if (user.PumpCurve is { } pumpCurve && App.GetService<HydroUIService>() is { } cooler)
                _ = RestoreCoolingCurveAsync(cooler, pumpCurve, user.SmartMode);
        }

        /// <summary>False when the page already runs what it did before.</summary>
        internal static bool RestoreFanCurve(FanControlSettings now, FanControlSettings before)
        {
            if (now.UnifiedMode == before.UnifiedMode && now.UnifiedPreset == before.UnifiedPreset)
                return false;

            now.UnifiedMode = before.UnifiedMode;
            if (now.HasCurve(before.UnifiedPreset))
                now.UnifiedPreset = before.UnifiedPreset;
            return true;
        }

        private static async Task RestoreCoolingCurveAsync(HydroUIService cooler, string curve, bool smartMode)
        {
            WaterCoolerSettings settings = cooler.GetSettings();
            if (settings.SmartModeEnabled == smartMode && settings.SmartModeCurveProfile == curve)
                return;

            if (settings.HasSmartModeCurve(curve))
                settings.SelectSmartModeCurve(curve);
            settings.SmartModeEnabled = smartMode;
            cooler.SaveSettings();

            if (!cooler.IsConnected)
                return;

            if (smartMode)
            {
                cooler.StartSmartMode();
                return;
            }

            cooler.StopSmartMode();
            try
            {
                await cooler.WritePumpModeAsync(settings.GetPumpVoltage()).ConfigureAwait(false);
                await cooler.WriteFanModeAsync(settings.GetFanSpeed()).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "[Presets] could not write the pump and fan speeds back");
            }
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