using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// The fan and cooling curves one half of a preset names. A switch that is off names none;
    /// a curve deleted since the half was saved reads as off. The curves themselves belong to
    /// the Fan Control and Hydro UI pages, so the lists are read again each time the card shows.
    /// </summary>
    public partial class PresetCurvesCard : UserControl
    {
        private CoolingVariant _cooling;
        private bool _loading;

        public PresetCurvesCard()
        {
            InitializeComponent();
            IsVisibleChanged += (_, e) => { if (e.NewValue is true) Load(FanCurveName, CoolingCurveName, _cooling); };

            // The card may hold the old name, unsaved or not, while the curve is renamed on its page.
            PresetCurves.FanCurveRenamed += (cooling, from, to) =>
            {
                if (cooling == _cooling && FanCurveName == from)
                    Load(to, CoolingCurveName, _cooling);
            };
            PresetCurves.CoolingCurveRenamed += (from, to) =>
            {
                if (CoolingCurveName == from)
                    Load(FanCurveName, to, _cooling);
            };
        }

        /// <summary>Raised when the user changes a switch or a curve.</summary>
        public event EventHandler? Edited;

        private string? FanCurveName => UseFanCurve.IsChecked == true ? FanCurve.Selected : null;

        private string? CoolingCurveName => UseCoolingCurve.IsChecked == true ? CoolingCurve.Selected : null;

        /// <summary>Shows a half's choices; null (a Default) shows both off.</summary>
        public void Load(CustomPreset? half, CoolingVariant cooling) =>
            Load(half?.FanCurveProfile, half?.CoolingCurveProfile, cooling);

        public void WriteTo(CustomPreset half)
        {
            half.FanCurveProfile = FanCurveName;
            half.CoolingCurveProfile = _cooling == CoolingVariant.Water ? CoolingCurveName : null;
        }

        private void Load(string? fanCurve, string? coolingCurve, CoolingVariant cooling)
        {
            _cooling = cooling;
            FanControlSettings fans = FanControlSettingsService.Load(cooling);
            WaterCoolerSettings? pump = App.GetService<HydroUIService>()?.GetSettings();
            CoolingRow.Visibility = cooling == CoolingVariant.Water && pump is not null ? Visibility.Visible : Visibility.Collapsed;

            _loading = true;
            ShowChoice(UseFanCurve, FanCurve,
                EcFanCurve.DefaultNames, fans.CustomCurves.Select(c => c.Name), fanCurve, whenOff: fans.UnifiedPreset);
            if (pump is not null)
                ShowChoice(UseCoolingCurve, CoolingCurve,
                    new[] { WaterCoolerSettings.DefaultCurveProfile }, pump.SmartModeCurveProfiles.Select(p => p.Name),
                    coolingCurve, whenOff: pump.SmartModeCurveProfile);
            _loading = false;
        }

        /// <summary>Off, the hidden picker waits on the curve its page runs: the first choice once switched on.</summary>
        private static void ShowChoice(Wpf.Ui.Controls.ToggleSwitch use, CurveProfilePicker picker,
            IEnumerable<string> defaults, IEnumerable<string> customs, string? name, string? whenOff)
        {
            string[] own = customs.ToArray();
            string[] stock = defaults.ToArray();
            bool named = stock.Contains(name) || own.Contains(name);
            use.IsChecked = named;
            picker.Show(stock, own, named ? name : whenOff);
            ShowWhenOn(use, picker);
        }

        private static void ShowWhenOn(Wpf.Ui.Controls.ToggleSwitch use, CurveProfilePicker picker) =>
            picker.Visibility = use.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        private void UseFanCurve_Toggled(object sender, RoutedEventArgs e) => OnToggled(UseFanCurve, FanCurve);

        private void UseCoolingCurve_Toggled(object sender, RoutedEventArgs e) => OnToggled(UseCoolingCurve, CoolingCurve);

        private void OnToggled(Wpf.Ui.Controls.ToggleSwitch use, CurveProfilePicker picker)
        {
            ShowWhenOn(use, picker);
            RaiseEdited();
        }

        private void Curve_Selected(object? sender, string name) => RaiseEdited();

        private void RaiseEdited()
        {
            if (!_loading)
                Edited?.Invoke(this, EventArgs.Empty);
        }
    }
}