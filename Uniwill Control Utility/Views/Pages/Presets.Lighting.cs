using System;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The keyboard backlight and light bar a profile sets: one each for the profile, not per
    /// cooling half, each with its own switch (off gives the device back what its page had before). They are
    /// shown, saved and undone with the profile, and written on each apply.
    /// </summary>
    public partial class Presets
    {
        private bool _showingLighting;

        // The lighting cards hold edits not yet saved: they apply whichever half the editor shows.
        private bool _lightingDirty;

        private void ShowLighting(PowerProfile profile)
        {
            _showingLighting = true;
            try
            {
                tsKeyboard.IsChecked = profile.Keyboard is not null;
                keyboardEditor.Load(profile.Keyboard ?? new());
                tsLightBar.IsChecked = profile.LightBar is not null;
                lightBarEditor.Load(profile.LightBar ?? new());
            }
            finally
            {
                _showingLighting = false;
            }

            _lightingDirty = false;
            SyncLightBarCard();
        }

        /// <summary>A light bar this machine cannot show stays as saved.</summary>
        private void WriteLighting(PowerProfile profile)
        {
            profile.Keyboard = tsKeyboard.IsChecked == true ? keyboardEditor.Read() : null;
            if (cardLightBar.Visibility == Visibility.Visible)
                profile.LightBar = tsLightBar.IsChecked == true ? lightBarEditor.Read() : null;
            _lightingDirty = false;
        }

        private static T? CopyOf<T>(T? value) where T : class =>
            value is null ? null : JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value));

        private void LightingSwitch_Toggled(object sender, RoutedEventArgs e) => LightingEdited();

        private void lightingEditor_Edited(object? sender, EventArgs e) => LightingEdited();

        private void LightingEdited()
        {
            if (_showingLighting)
                return;

            _lightingDirty = true;
            _editorDirty = true;
            SyncLightBarCard();
            RefreshPendingActions();
        }

        /// <summary>The card shows where the machine has a light bar and Settings shows its page.</summary>
        private async Task ShowLightBarCardAsync()
        {
            bool shown = Settings.Default.EnableLightBarNavigation && await LightingApplier.HasLightBarAsync();
            cardLightBar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>A keyboard streaming to the light bar owns it: the card waits until that stops.</summary>
        private void SyncLightBarCard() =>
            cardLightBar.IsEnabled = !(tsKeyboard.IsChecked == true && keyboardEditor.Read().DrivesLightBar);
    }
}
