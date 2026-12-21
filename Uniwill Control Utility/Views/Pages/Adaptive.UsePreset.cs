using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// "Use Preset": one of the user's presets runs for the shown game in place of the page's
    /// own CPU/GPU, Hydro UI and Fan Control settings. Those cards and this one switch each
    /// other off, so exactly one side drives the hardware.
    /// </summary>
    public partial class Adaptive
    {
        /// <summary>The last preset switch. The tick waits for it, so a game's own settings land after it.</summary>
        private Task _presetSwitch = Task.CompletedTask;
        private bool _fillingGamePresets;

        private string? GamePresetKey => (cbxGamePreset.SelectedItem as PresetSelection)?.Key;

        /// <summary>
        /// Shows a game's saved choice. Called before the other cards load: off comes first so
        /// their switches may go on, and the list is set while off so nothing applies twice.
        /// </summary>
        private void LoadGamePresetToUI(AdaptivePreset game)
        {
            if (!game.PresetEnabled)
                cbxPresetEnabled.IsChecked = false;

            FillGamePresets(game.PresetKey);
            cbxPresetEnabled.IsChecked = game.PresetEnabled;
        }

        /// <summary>Lists every preset and selects one: the user's own when none is saved, or that one was deleted.</summary>
        private void FillGamePresets(string? key)
        {
            string? selected = (PresetProfiles.Resolve(key) ?? PresetProfiles.Resolve(Settings.Default.presetProfile))?.Key;
            PresetSelection[] presets = PresetProfiles.Catalog.All().ToArray();

            _fillingGamePresets = true;
            cbxGamePreset.ItemsSource = presets;
            cbxGamePreset.SelectedItem = presets.FirstOrDefault(p => p.Key == selected);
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

        private void cbxPresetEnabled_Toggled(object sender, RoutedEventArgs e)
        {
            bool enabled = cbxPresetEnabled.IsChecked == true;
            if (enabled)
            {
                // Before the preset: switching these off puts the pages' own settings back,
                // and the preset's curves go on top of them.
                cbxWcEnabled.IsChecked = false;
                cbxEcFanEnabled.IsChecked = false;
            }

            SyncGamePreset();

            // After it: switching this off re-applies the running preset, by now the game's.
            if (enabled)
                cbxTuningEnabled.IsChecked = false;
        }

        /// <summary>Runs the chosen preset while Adaptive Mode runs with the switch on, else the user's own.</summary>
        private void SyncGamePreset()
        {
            bool on = start && Settings.Default.isAdaptiveModeRunning && cbxPresetEnabled.IsChecked == true;
            string? key = on ? GamePresetKey : null;
            if (_deviceApplier is not null && key != AdaptiveGame.Preset)
                _presetSwitch = _deviceApplier.SetGamePresetAsync(key);
        }
    }
}