using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// "Use Preset": the base preset a game runs, and the overrides it carries over it. The
    /// base preset "Current preset" switches nothing; another one runs in place of the user's own while
    /// the game does. CPU/GPU tuning, the CPU frequency window, Hydro UI and Fan Control each go
    /// on top of whichever preset runs, switched on one by one.
    /// </summary>
    public partial class Adaptive
    {
        /// <summary>The last preset switch. The tick waits for it, so a game's own settings land after it.</summary>
        private Task _presetSwitch = Task.CompletedTask;
        private bool _fillingGamePresets;

        /// <summary>A base preset in the list; a null key is "Current preset".</summary>
        private sealed record BasePreset(string? Key, string DisplayName);

        /// <summary>The chosen base preset's key; null for "Current preset".</summary>
        private string? GamePresetKey => (cbxGamePreset.SelectedItem as BasePreset)?.Key;

        private void LoadGamePresetToUI(AdaptivePreset game) => FillGamePresets(game.PresetKey);

        /// <summary>Lists "Current preset" and every preset, and selects one: "Current preset" when none is saved, or that one was deleted.</summary>
        private void FillGamePresets(string? key)
        {
            BasePreset[] presets = PresetProfiles.Catalog.All()
                .Select(p => new BasePreset(p.Key, p.DisplayName))
                .Prepend(new BasePreset(null, LocalizationService.Get("Current preset")))
                .ToArray();
            string? selected = PresetProfiles.Resolve(key)?.Key;

            _fillingGamePresets = true;
            cbxGamePreset.ItemsSource = presets;
            cbxGamePreset.SelectedItem = presets.First(p => p.Key == selected);
            _fillingGamePresets = false;
            SyncGamePreset();
        }

        private void OnPresetProfilesChanged(object? sender, EventArgs e) =>
            Dispatcher.InvokeAsync(() => FillGamePresets(GamePresetKey));

        private void cbxGamePreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_fillingGamePresets)
                SyncGamePreset();
        }

        /// <summary>Runs the base preset while its game does, else the user's own.</summary>
        private void SyncGamePreset()
        {
            if (!Live)
                return;

            string? key = GamePresetKey;
            if (_deviceApplier is not null && key != AdaptiveGame.Preset)
                _presetSwitch = _deviceApplier.SetGamePresetAsync(key);
        }

        /// <summary>
        /// A whole preset apply (a base preset switch, a cooler change, a charger change) writes
        /// the preset's own CPU, frequency and curves over the game's overrides: the next tick
        /// puts back the ones that are on.
        /// </summary>
        private void OnPresetApplied(object? sender, EventArgs e) =>
            Dispatcher.InvokeAsync(() =>
            {
                if (!Live)
                    return;

                _lastTuningKey = null;
                _tuningApplied = default;
                lastWcPump = PumpVoltage.Off;
                lastWcFan = FanSpeed.Off;
                lastWcRgbMode = RgbState.Off;
                lastWcRgbColor = RgbColor.Red;
                _lastWcCurve = WcCurveUnknown;
                lastEcFanPreset = lastEcFanCpuPreset = lastEcFanGpuPreset = "";

                // A CCD choice in the preset has just reached every process, the game's too.
                _affinityGiven.Clear();
                _ = RefreshRunningAppsAsync();
            });
    }
}
