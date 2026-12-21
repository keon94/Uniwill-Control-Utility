using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Scripts.Misc;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The Hydro UI card's Cooling Curve: one of the Hydro UI page's curves runs in Smart Mode
    /// while the game does, or none keeps the card's fixed pump and fan speeds. The user's own
    /// Smart Mode and curve come back when the card gives the cooler back
    /// (<see cref="DeviceApplier.DisableWatercoolerOverrideAsync"/>).
    /// </summary>
    public partial class Adaptive
    {
        // Not a curve name: the next tick runs whatever is chosen.
        private const string WcCurveUnknown = "\u0001";
        private string? _lastWcCurve = WcCurveUnknown;
        private bool _fillingWcCurves;

        /// <summary>A Cooling Curve choice; a null name is the fixed speeds.</summary>
        private sealed record WcCurveChoice(string? Name, string DisplayName);

        /// <summary>The chosen curve; null for the fixed speeds.</summary>
        private string? WcCurve => (cbxWcCoolingCurve.SelectedItem as WcCurveChoice)?.Name;

        /// <summary>Lists the fixed speeds and the Hydro UI page's curves (Default first); a curve gone since selects the fixed speeds.</summary>
        private void FillWcCurves(string? selected)
        {
            WcCurveChoice[] choices = (_hydroUIService?.GetSettings().SmartModeCurveProfiles.Select(p => p.Name) ?? Enumerable.Empty<string>())
                .Prepend(Models.WaterCoolerSettings.DefaultCurveProfile)
                .Select(name => new WcCurveChoice(name, name))
                .Prepend(new WcCurveChoice(null, LocalizationService.Get("Fixed pump and fan speed")))
                .ToArray();

            _fillingWcCurves = true;
            cbxWcCoolingCurve.ItemsSource = choices;
            cbxWcCoolingCurve.SelectedItem = choices.FirstOrDefault(c => c.Name == selected) ?? choices[0];
            _fillingWcCurves = false;
            SyncWcRows();
        }

        private void cbxWcCoolingCurve_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_fillingWcCurves)
                SyncWcRows();
        }

        /// <summary>The fixed speeds show only while they apply: no curve chosen, Smart Mode not running.</summary>
        private void SyncWcRows() =>
            spWcPumpFan.Visibility = WcCurve is null && _hydroUIService?.IsSmartModeActive != true
                ? Visibility.Visible
                : Visibility.Collapsed;

        /// <summary>
        /// Runs the chosen curve in Smart Mode, or, back on the fixed speeds, the user's own Smart
        /// Mode. The fixed speeds then follow in the same tick.
        /// </summary>
        private void RunWcCurveIfChanged()
        {
            string? curve = WcCurve;
            if (curve == _lastWcCurve || _hydroUIService is not { } cooler || _deviceApplier is not { } devices)
                return;

            bool first = _lastWcCurve == WcCurveUnknown;
            _lastWcCurve = curve;
            if (curve is null)
            {
                if (!first)
                    devices.RestoreWatercoolerSmartMode();
                return;
            }

            Models.WaterCoolerSettings settings = cooler.GetSettings();
            if (PresetCurves.SelectCoolingCurve(settings, curve, turnSmartModeOn: true))
                cooler.SaveSettings();
            if (cooler.IsConnected)
                cooler.StartSmartMode();
            DiagnosticLogger.LogInfo($"[Adaptive] Hydro UI: cooling curve '{curve}' in Smart Mode");
        }

        /// <summary>A curve renamed on the Hydro UI page keeps its games.</summary>
        private void OnCoolingCurveRenamed(string from, string to) =>
            Dispatcher.InvokeAsync(() =>
            {
                foreach (string name in adaptivePresetManager.GetPresetNames().ToList())
                {
                    if (adaptivePresetManager.GetPreset(name) is { } game && game.WcCoolingCurve == from)
                    {
                        game.WcCoolingCurve = to;
                        adaptivePresetManager.SavePreset(name, game);
                    }
                }

                string? shown = WcCurve == from ? to : WcCurve;
                if (_lastWcCurve == from)
                    _lastWcCurve = to;
                FillWcCurves(shown);
            });
    }
}
