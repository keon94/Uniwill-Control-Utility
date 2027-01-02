using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>The Settings card of <see cref="CpuThrottlingPreventionService"/>.</summary>
    public partial class CpuThrottlingPreventionCard : UserControl
    {
        // The items of cbxOrder.
        private const int TjMaxFirst = 0;
        private const int FanFirst = 1;

        public CpuThrottlingPreventionCard()
        {
            InitializeComponent();
            Loaded += (_, _) => ShowSetting();
        }

        private void ShowSetting()
        {
            togEnabled.IsChecked = Settings.Default.CpuThrottlingPrevention;
            togOnBattery.IsChecked = Settings.Default.CpuThrottlingOnBattery;
            cbxOrder.SelectedIndex = Settings.Default.CpuThrottlingFanFirst ? FanFirst : TjMaxFirst;
            panelNumbers.EnableOrGrey(Settings.Default.CpuThrottlingPrevention);
        }

        private void togEnabled_Click(object sender, RoutedEventArgs e)
        {
            Settings.Default.CpuThrottlingPrevention = togEnabled.IsChecked == true;
            Settings.Default.Save();
            ShowSetting();
        }

        private void togOnBattery_Click(object sender, RoutedEventArgs e)
        {
            Settings.Default.CpuThrottlingOnBattery = togOnBattery.IsChecked == true;
            Settings.Default.Save();
        }

        private void cbxOrder_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            bool fanFirst = cbxOrder.SelectedIndex == FanFirst;
            if (fanFirst == Settings.Default.CpuThrottlingFanFirst)
                return;

            Settings.Default.CpuThrottlingFanFirst = fanFirst;
            Settings.Default.Save();
        }
    }
}
