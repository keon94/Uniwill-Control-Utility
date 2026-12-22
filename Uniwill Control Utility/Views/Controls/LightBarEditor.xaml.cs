using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// The front light bar as a preset or a game sets it. It edits a copy: <see cref="Load"/>
    /// shows one, <see cref="Read"/> gives it back, and every change raises <see cref="Edited"/>;
    /// the host applies it.
    /// </summary>
    public partial class LightBarEditor : UserControl
    {
        private bool _loading;

        public LightBarEditor() => InitializeComponent();

        /// <summary>A control changed: not raised while <see cref="Load"/> shows a value.</summary>
        public event EventHandler? Edited;

        public void Load(LightBarLighting lightBar)
        {
            _loading = true;
            try
            {
                TsLightBarPower.IsChecked = lightBar.Power;
                LbColorPicker.SelectedColor = Color.FromRgb(lightBar.ColorR, lightBar.ColorG, lightBar.ColorB);
                LbBrightnessSlider.Value = Math.Clamp(lightBar.Brightness, 10, 100);
                LbEffect.SelectedIndex = Math.Clamp(lightBar.Effect, 0, 5);
                LbSpeedSlider.Value = Math.Clamp(lightBar.Speed, 0, 11);
                // A value already shown raises no change: the labels follow here too.
                LbBrightnessValueText.Text = ((int)LbBrightnessSlider.Value).ToString();
                LbSpeedValueText.Text = ((int)LbSpeedSlider.Value).ToString();
                SpLbSpeed.Visibility = LbEffect.SelectedIndex != 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            finally
            {
                _loading = false;
            }
        }

        public LightBarLighting Read() => new()
        {
            Power = TsLightBarPower.IsChecked == true,
            ColorR = LbColorPicker.SelectedColor.R,
            ColorG = LbColorPicker.SelectedColor.G,
            ColorB = LbColorPicker.SelectedColor.B,
            Brightness = (int)LbBrightnessSlider.Value,
            Effect = LbEffect.SelectedIndex,
            Speed = (int)LbSpeedSlider.Value,
        };

        private void RaiseEdited()
        {
            if (!_loading)
                Edited?.Invoke(this, EventArgs.Empty);
        }

        private void TsLightBarPower_Toggled(object sender, RoutedEventArgs e) => RaiseEdited();

        private void LbColorPicker_ColorChangedDelayed(object sender, EventArgs e) => RaiseEdited();

        private void LbBrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (LbBrightnessValueText is not null)
                LbBrightnessValueText.Text = ((int)LbBrightnessSlider.Value).ToString();
            RaiseEdited();
        }

        /// <summary>Static has no speed.</summary>
        private void LbEffect_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SpLbSpeed is not null)
                SpLbSpeed.Visibility = LbEffect.SelectedIndex != 0 ? Visibility.Visible : Visibility.Collapsed;
            RaiseEdited();
        }

        private void LbSpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (LbSpeedValueText is not null)
                LbSpeedValueText.Text = ((int)LbSpeedSlider.Value).ToString();
            RaiseEdited();
        }
    }
}
