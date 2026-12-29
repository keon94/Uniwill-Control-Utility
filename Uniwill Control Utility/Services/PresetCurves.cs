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
    /// names no cooling curve, or one deleted since, gives the pump back the settings it had before
    /// presets set it; without a fan curve the firmware runs the fans (<see cref="PresetFans"/>).
    /// </summary>
    public static class PresetCurves
    {
        /// <summary>The user's own selections, noted while a game's preset runs.</summary>
        private sealed record PageCurves(FanControlSettings Air, FanControlSettings Water, bool SmartMode, string? PumpCurve);

        private static PageCurves? _userPages;

        /// <summary>The pump's Smart Mode and its curve.</summary>
        private sealed record PumpMode(bool SmartMode, string Curve);

        private static readonly BeforePreset<PumpMode> OwnPump = new("pump-before-preset");

        /// <summary>A fan curve of one cooling was renamed (cooling, old name, new name).</summary>
        public static event Action<CoolingVariant, string, string>? FanCurveRenamed;

        /// <summary>A pump curve was renamed (old name, new name).</summary>
        public static event Action<string, string>? CoolingCurveRenamed;

        /// <summary>Selects the curves of the half <paramref name="presetKey"/> applies now.</summary>
        public static void Select(string? presetKey)
        {
            if (PresetProfiles.Resolve(presetKey) is { } selection)
                Select(PresetProfiles.SettingsFor(selection));
        }

        /// <summary>The same for a half; null for a Default, which names none.</summary>
        public static void Select(CustomPreset? half)
        {
            if (half?.FanCurveProfile is { } fanCurve)
                SelectFanCurve(fanCurve);
            if (PresetProfiles.CurrentVariant == CoolingVariant.Water)
                SelectCooling(half?.CoolingCurveProfile);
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
            if (OwnPump.Read() is { } own && own.Curve == from)
                OwnPump.Replace(own with { Curve = to });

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
                DiagnosticLogger.LogInfo($"[Presets] fan curve '{name}' no longer exists; the firmware runs the fans");
                return false;
            }

            if (settings.UnifiedMode && settings.UnifiedPreset == name)
                return false;

            settings.UnifiedMode = true;
            settings.UnifiedPreset = name;
            return true;
        }

        private static void SelectCooling(string? name)
        {
            // A game's own pump: it gives the pump back when it ends, then this runs.
            if (App.GetService<HydroUIService>() is not { } cooler || App.GetService<DeviceApplier>()?.IsWatercoolerOverridden == true)
                return;

            WaterCoolerSettings settings = cooler.GetSettings();
            if (name is null || !settings.HasSmartModeCurve(name))
            {
                if (name is not null)
                    DiagnosticLogger.LogInfo($"[Presets] cooling curve '{name}' no longer exists");
                if (OwnPump.Take() is { } own)
                    _ = RestoreCoolingCurveAsync(cooler, own.Curve, own.SmartMode);
                return;
            }

            OwnPump.Keep(() => new PumpMode(settings.SmartModeEnabled, settings.SmartModeCurveProfile));
            if (SelectCoolingCurve(settings, name))
            {
                cooler.SaveSettings();
                DiagnosticLogger.LogInfo($"[Presets] cooling curve selected: {name}");
            }

            if (cooler.IsConnected)
                cooler.StartSmartMode();
        }
        /// <summary>
        /// Selects the pump's curve and Smart Mode, which runs it. False when that changes nothing
        /// or the curve is gone.
        /// </summary>
        internal static bool SelectCoolingCurve(WaterCoolerSettings settings, string name)
        {
            if (!settings.HasSmartModeCurve(name) || (settings.SmartModeCurveProfile == name && settings.SmartModeEnabled))
                return false;

            settings.SelectSmartModeCurve(name);
            settings.SmartModeEnabled = true;
            return true;
        }
    }
}