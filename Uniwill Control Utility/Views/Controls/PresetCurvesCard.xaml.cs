using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// The fan and cooling curves one half of a preset names. A switch that is off names none;
    /// a curve deleted since the half was saved reads as off. The cooling curve is Water's only.
    /// </summary>
    public partial class PresetCurvesCard : UserControl
    {
        private CoolingVariant _cooling;

        public PresetCurvesCard() => InitializeComponent();

        /// <summary>Raised when the user changes a switch or a curve.</summary>
        public event EventHandler? Edited;

        /// <summary>Shows a half's choices; null (a Default) shows both off.</summary>
        public void Load(CustomPreset? half, CoolingVariant cooling)
        {
            _cooling = cooling;
            FanCurve.Show(half?.FanCurveProfile, cooling);
            bool pump = CoolingCurve.Show(half?.CoolingCurveProfile, cooling);
            CoolingRow.Visibility = cooling == CoolingVariant.Water && pump ? Visibility.Visible : Visibility.Collapsed;
        }

        public void WriteTo(CustomPreset half)
        {
            half.FanCurveProfile = FanCurve.Selected;
            half.CoolingCurveProfile = _cooling == CoolingVariant.Water ? CoolingCurve.Selected : null;
        }

        private void Row_Edited(object? sender, EventArgs e) => Edited?.Invoke(this, EventArgs.Empty);
    }
}