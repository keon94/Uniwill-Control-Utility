using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts.Misc;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The Fan Control and Hydro UI cards' curves, a preset half's own: each half names a curve
    /// of the Fan Control page, and Water one of the Hydro UI page. While the game runs, the half
    /// for the cooling now has its fan curve on the fans and its cooling curve in Smart Mode. A
    /// half that names none runs what the page does, which its card shows. The user's own come
    /// back when a card gives its device back (<see cref="DeviceApplier.DisableEcFanOverrideAsync"/>,
    /// <see cref="DeviceApplier.DisableWatercoolerOverrideAsync"/>).
    /// </summary>
    public partial class Adaptive
    {
        // Not a curve: the next tick runs whatever the half names.
        private const string CurveUnknown = "\u0001";
        private string? _lastFanCurve = CurveUnknown;
        private string? _lastWcCurve = CurveUnknown;

        private HalfEditor FanCurveEditor() =>
            new((half, cooling) => fanCurveRow.Show(half.FanCurveProfile, cooling),
                half => half.FanCurveProfile = fanCurveRow.Selected);

        /// <summary>Water only: there is no liquid cooler on Air.</summary>
        private HalfEditor CoolingCurveEditor() =>
            new((half, cooling) =>
                {
                    bool shown = cooling == CoolingVariant.Water && coolingCurveRow.Show(half.CoolingCurveProfile, cooling);
                    spWcCurve.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                },
                half =>
                {
                    if (spWcCurve.Visibility == Visibility.Visible)
                        half.CoolingCurveProfile = coolingCurveRow.Selected;
                });

        /// <summary>A curve picked goes into the half shown at once, like every edit here.</summary>
        private void curveRow_Edited(object? sender, EventArgs e)
        {
            CustomPreset half = _halves.For(_halves.Shown);
            if (sender == fanCurveRow)
                half.FanCurveProfile = fanCurveRow.Selected;
            else
                half.CoolingCurveProfile = coolingCurveRow.Selected;
        }

        private void ResetCurveTracking() => _lastFanCurve = _lastWcCurve = CurveUnknown;

        /// <summary>The half's fan curve on the fans, once per change of curve or of its values.</summary>
        private async Task ApplyEcFanIfNeededAsync()
        {
            AdaptivePreset running = ShownAsRun();
            if (!running.EcFanEnabled || _deviceApplier is not { } devices)
                return;

            CoolingVariant cooling = PresetProfiles.CurrentVariant;
            FanControlSettings fans = FanControlSettingsService.Load(cooling);
            string name = running.TuningFor(cooling).FanCurveProfile is { } own && fans.HasCurve(own) ? own : fans.UnifiedPreset;
            EcFanCurve curve = fans.CurveOf(name);
            int[] temps = fans.UnifiedTempThresholds ?? EcFanCurve.CpuTemperatures;
            string key = $"{cooling}|{name}|{string.Join(',', curve.Duties)}|{string.Join(',', curve.MaxDuties ?? new())}|{string.Join(',', temps)}";
            if (key == _lastFanCurve)
                return;

            _lastFanCurve = key;
            await devices.ApplyEcFanFromPresetAsync(true, name, curve.Duties.ToArray(), null, null, temps, temps, curve.MaxDuties?.ToArray()).ConfigureAwait(true);
            DiagnosticLogger.LogInfo($"[Adaptive] Fan Control: {cooling} fan curve '{name}'");
        }

        /// <summary>
        /// Runs Water's cooling curve in Smart Mode, once per change; a half that names none (or
        /// one deleted since) gives the user's own Smart Mode and curve back.
        /// </summary>
        private void RunWcCurveIfChanged()
        {
            string? curve = ShownAsRun().TuningWater.CoolingCurveProfile;
            if (curve == _lastWcCurve || _hydroUIService is not { } cooler || _deviceApplier is not { } devices)
                return;

            bool first = _lastWcCurve == CurveUnknown;
            _lastWcCurve = curve;
            WaterCoolerSettings settings = cooler.GetSettings();
            if (curve is null || !settings.HasSmartModeCurve(curve))
            {
                if (!first)
                    devices.RestoreWatercoolerSmartMode();
                return;
            }

            if (PresetCurves.SelectCoolingCurve(settings, curve))
                cooler.SaveSettings();
            if (cooler.IsConnected)
                cooler.StartSmartMode();
            DiagnosticLogger.LogInfo($"[Adaptive] Hydro UI: cooling curve '{curve}' in Smart Mode");
        }

        private void OnFanCurveRenamed(CoolingVariant cooling, string from, string to) =>
            RenameInGames(ShownHalves, game => game.TuningFor(cooling).FanCurveProfile == from,
                game => game.TuningFor(cooling).FanCurveProfile = to);
        private void OnCoolingCurveRenamed(string from, string to)
        {
            RenameInGames(ShownHalves, game => game.TuningWater.CoolingCurveProfile == from,
                game => game.TuningWater.CoolingCurveProfile = to);
            Dispatcher.InvokeAsync(() =>
            {
                if (_lastWcCurve == from)
                    _lastWcCurve = to;
            });
        }

        /// <summary>The halves as edited, which the shown game's settings get on Save.</summary>
        private AdaptivePreset ShownHalves() => new() { TuningAir = _halves.Air, TuningWater = _halves.Water };

        /// <summary>A profile renamed on its page keeps the games that name it, saved and shown.</summary>
        private void RenameInGames(Func<AdaptivePreset> shown, Func<AdaptivePreset, bool> namesIt, Action<AdaptivePreset> rename) =>
            Dispatcher.InvokeAsync(() =>
            {
                foreach (string name in adaptivePresetManager.GetPresetNames().ToList())
                {
                    if (adaptivePresetManager.GetPreset(name) is { } game && namesIt(game))
                    {
                        rename(game);
                        adaptivePresetManager.SavePreset(name, game);
                    }
                }

                AdaptivePreset edited = shown();
                if (namesIt(edited))
                    rename(edited);
                ReadParent();
                ShowBaseChange();
            });
    }
}