using System;
using System.Text.Json;
using System.Windows;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// Keyboard RGB and the light bar: each card takes its device over for the running game
    /// while its switch is on, and the tick writes the card's values whenever they change. The
    /// editors are the ones a preset uses (<see cref="Controls.KeyboardLightingEditor"/>,
    /// <see cref="Controls.LightBarEditor"/>).
    /// </summary>
    public partial class Adaptive
    {
        // What the tick last wrote, as JSON; null writes again.
        private string? _lastKeyboard;
        private string? _lastLightBar;
        private bool _lbHiddenBySync;

        private void ResetLightingTracking() => (_lastKeyboard, _lastLightBar) = (null, null);

        private void LoadLightingToUI(AdaptivePreset preset)
        {
            keyboardEditor.Load(preset.Keyboard);
            lightBarEditor.Load(preset.LightBar);
            ApplyLbSyncGate();
        }

        private void cbxKbEnabled_Toggled(object sender, RoutedEventArgs e)
        {
            // Only the running game's cards take a device over
            if (!Live)
                return;

            if (cbxKbEnabled.IsChecked == true)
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

            if (cbxLbEnabled.IsChecked == true)
            {
                _deviceApplier?.EnableLightBarOverride();
                _lastLightBar = null;
            }
            else
            {
                _deviceApplier?.DisableLightBarOverride();
            }
        }

        /// <summary>The next tick writes the edit; light bar sync may hand the strip to the streamer.</summary>
        private void keyboardEditor_Edited(object? sender, EventArgs e) => ApplyLbSyncGate();

        /// <summary>A light bar edit is written at once, as the Light Bar page does.</summary>
        private void lightBarEditor_Edited(object? sender, EventArgs e)
        {
            if (Live)
                ApplyLightBarIfNeeded();
        }

        private void ApplyKeyboardIfNeeded()
        {
            if (cbxKbEnabled.IsChecked != true || _deviceApplier is null)
                return;

            KeyboardLighting keyboard = keyboardEditor.Read();
            string key = JsonSerializer.Serialize(keyboard);
            if (key == _lastKeyboard)
                return;

            _lastKeyboard = key;
            LightingApplier.ApplyKeyboard(_deviceApplier, keyboard);
        }

        private void ApplyLightBarIfNeeded()
        {
            if (!Settings.Default.EnableLightBarNavigation
                || cbxLbEnabled.IsChecked != true
                || sdLightBar.Visibility != Visibility.Visible
                || _hidService is null)
                return;

            LightBarLighting lightBar = lightBarEditor.Read();
            string key = JsonSerializer.Serialize(lightBar);
            if (key == _lastLightBar)
                return;

            _lastLightBar = key;
            LightingApplier.WriteLightBar(_hidService, lightBar);
        }

        /// <summary>
        /// While BetterRGB streams with light bar sync, the streamer owns the front strip: the
        /// Light Bar card hides (its writes would fight the sync) and gives the strip back. It
        /// shows again when sync turns off.
        /// </summary>
        private void ApplyLbSyncGate()
        {
            if (keyboardEditor.Read().DrivesLightBar)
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
