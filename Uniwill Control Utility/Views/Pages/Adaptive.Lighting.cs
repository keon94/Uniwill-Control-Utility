using System;
using System.Windows;
using Newtonsoft.Json;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// Keyboard RGB and the light bar: each card takes its device over for the running game
    /// while its switch is on, and the tick runs the profile the card names whenever that one,
    /// or what it holds, changes. The keyboard's goes on its page, which the user gets back when
    /// the game ends; the light bar's only runs.
    /// </summary>
    public partial class Adaptive
    {
        // The profile the tick last ran, as JSON; null runs it again.
        private string? _lastKeyboard;
        private string? _lastLightBar;
        private bool _lbHiddenBySync;

        private void ResetLightingTracking() => (_lastKeyboard, _lastLightBar) = (null, null);

        private void LoadKeyboardToUI(AdaptivePreset preset)
        {
            keyboardRow.Show(preset.KbProfile);
            ApplyLbSyncGate();
        }

        private void cbxKbEnabled_Toggled(object sender, RoutedEventArgs e)
        {
            // Only the running game's cards take a device over
            if (!Live)
                return;

            if (ShownAsRun().KbEnabled)
            {
                _deviceApplier?.EnableKeyboardOverride();
                _lastKeyboard = null;
            }
            else
            {
                _deviceApplier?.DisableKeyboardOverride();
            }
        }

        private void cbxLbEnabled_Toggled(object sender, RoutedEventArgs e)
        {
            // The light bar is off limits while Settings hides its page.
            if (cbxLbEnabled.IsChecked == true && !Settings.Default.EnableLightBarNavigation)
            {
                cbxLbEnabled.IsChecked = false;
                return;
            }

            if (!Live)
                return;

            if (RunsLightBar)
            {
                _deviceApplier?.EnableLightBarOverride();
                _lastLightBar = null;
            }
            else
            {
                _deviceApplier?.DisableLightBarOverride();
            }
        }

        /// <summary>The next tick runs the pick; light bar sync may hand the strip to the streamer.</summary>
        private void keyboardRow_Edited(object? sender, EventArgs e) => ApplyLbSyncGate();

        private void lightBarRow_Edited(object? sender, EventArgs e)
        {
            if (Live)
                ApplyLightBarIfNeeded();
        }

        private LightingProfile<KeyboardLook>? ShownKeyboard => LightingProfiles.Keyboard.Find(keyboardRow.Selected);

        private void ApplyKeyboardIfNeeded()
        {
            if (!ShownAsRun().KbEnabled || ShownKeyboard is not { } profile)
                return;

            string key = JsonConvert.SerializeObject(profile);
            if (key == _lastKeyboard)
                return;

            _lastKeyboard = key;
            LightingProfiles.Keyboard.Select(profile.Name);
        }

        private void ApplyLightBarIfNeeded()
        {
            if (!RunsLightBar || _lighting?.LightBar is not { } strip || LightingProfiles.LightBar.Find(lightBarRow.Selected) is not { } profile)
                return;

            string key = JsonConvert.SerializeObject(profile);
            if (key == _lastLightBar)
                return;

            _lastLightBar = key;
            LightingApplier.WriteLightBar(strip, profile.Look);
        }

        private void OnKeyboardProfileRenamed(string from, string to) =>
            RenameInGames(() => _game, game => game.KbProfile == from, game => game.KbProfile = to);

        private void OnLightBarProfileRenamed(string from, string to) =>
            RenameInGames(() => _game, game => game.LbProfile == from, game => game.LbProfile = to);

        /// <summary>
        /// While BetterRGB streams with light bar sync, the streamer owns the front strip: the
        /// Light Bar card hides (its writes would fight the sync) and gives the strip back. It
        /// shows again when sync turns off.
        /// </summary>
        private void ApplyLbSyncGate()
        {
            if (ShownKeyboard?.Look.DrivesLightBar == true)
            {
                if (sdLightBar.Visibility == Visibility.Visible)
                {
                    _lbHiddenBySync = true;
                    sdLightBar.Visibility = Visibility.Collapsed;
                    sdLightBar.IsEnabled = false;
                    _deviceApplier?.DisableLightBarOverride();
                }
            }
            else if (_lbHiddenBySync)
            {
                sdLightBar.IsEnabled = true;
                if (Settings.Default.EnableLightBarNavigation)
                    sdLightBar.Visibility = Visibility.Visible;
                _lbHiddenBySync = false;
            }
        }
    }
}
