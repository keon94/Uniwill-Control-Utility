using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using Settings = Uniwill_Control_Utility.Properties.Settings;

namespace Uniwill_Control_Utility.Views.Windows
{
    /// <summary>
    /// The title bar's "Active Preset" box: the running preset, after the Air or Water icon
    /// of the cooling half it was applied with, and "for {game}" while a game
    /// replaces the user's preset. Redrawn on events only: an apply, a selection or profile change, a game.
    /// </summary>
    public partial class MainWindow
    {
        // The Presets page's Air and Water glyphs.
        private const string AirGlyph = "";
        private const string WaterGlyph = "";

        private void SetupActivePresetBox()
        {
            PresetProfileApplier.Applied += OnActivePresetInputChanged;
            PresetProfiles.Changed += OnActivePresetInputChanged;
            AdaptiveGame.Changed += OnActivePresetInputChanged;
            Settings.Default.PropertyChanged += OnSettingChanged;
            UpdateActivePresetBox();
        }

        private void TearDownActivePresetBox()
        {
            PresetProfileApplier.Applied -= OnActivePresetInputChanged;
            PresetProfiles.Changed -= OnActivePresetInputChanged;
            AdaptiveGame.Changed -= OnActivePresetInputChanged;
            Settings.Default.PropertyChanged -= OnSettingChanged;
        }

        private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.presetProfile))
                OnActivePresetInputChanged(sender, EventArgs.Empty);
        }

        // Any thread may raise these; queued so a burst (apply, then the selection save) draws once.
        private void OnActivePresetInputChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(UpdateActivePresetBox, DispatcherPriority.Background);

        private void UpdateActivePresetBox()
        {
            string preset = PresetProfileApplier.DisplayName(PresetProfiles.RunningKey);
            ActivePresetText.Text = AdaptiveGame.Current is { } game && AdaptiveGame.ReplacesPreset
                ? LocalizationService.Format("{0} for {1}", preset, game)
                : preset;

            CoolingVariant? variant = PresetProfileApplier.LastAppliedVariant;
            ActivePresetVariantIcon.Visibility = variant is null ? Visibility.Collapsed : Visibility.Visible;
            ActivePresetVariantIcon.Glyph = variant == CoolingVariant.Water ? WaterGlyph : AirGlyph;
        }
    }
}
