using System;
using System.Threading.Tasks;
using System.Windows;
using UCU.Contracts;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The keyboard and light bar profiles a preset runs: one each for the preset, not per cooling
    /// half, each with its own switch (off runs the user's own). They are shown, saved and undone
    /// with the preset, and run on each apply.
    /// </summary>
    public partial class Presets
    {
        // The lighting card holds edits not yet saved: they apply whichever half the editor shows.
        private bool _lightingDirty;

        private void ShowLighting(PowerProfile preset)
        {
            keyboardRow.Show(preset.KeyboardProfile);
            lightBarRow.Show(preset.LightBarProfile);
            _lightingDirty = false;
            SyncLightBarRow();
        }

        /// <summary>A light bar this machine cannot show stays as saved.</summary>
        private void WriteLighting(PowerProfile preset)
        {
            preset.KeyboardProfile = keyboardRow.Selected;
            if (spLightBar.Visibility == Visibility.Visible)
                preset.LightBarProfile = lightBarRow.Selected;
            _lightingDirty = false;
        }

        private void lightingRow_Edited(object? sender, EventArgs e)
        {
            _lightingDirty = true;
            _editorDirty = true;
            SyncLightBarRow();
            RefreshPendingActions();
        }

        /// <summary>
        /// The row shows where the machine has a light bar and Settings shows its page. Without
        /// vendor support the whole card is grayed out, and the row shows with it.
        /// </summary>
        private async Task ShowLightBarRowAsync()
        {
            bool shown = Settings.Default.EnableLightBarNavigation
                && (!ThisLaptop.Supports(LaptopFeatures.Lighting) || await LightingApplier.HasLightBarAsync());
            spLightBar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>A keyboard streaming to the light bar owns it: the row waits until that stops.</summary>
        private void SyncLightBarRow() =>
            lightBarRow.EnableOrGrey(LightingProfiles.Keyboard.Find(keyboardRow.Selected)?.Look.DrivesLightBar != true);
    }
}