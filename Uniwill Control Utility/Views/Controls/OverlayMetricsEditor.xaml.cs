using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>The metrics an overlay shows, for the Overlay page's and a game's own.</summary>
public partial class OverlayMetricsEditor : UserControl
{
    private readonly HydroUIService? _hydroUi = App.GetService<HydroUIService>();
    private readonly FlydigiCoolerHidService? _flydigi = App.GetService<FlydigiCoolerHidService>();

    public OverlayMetricsEditor()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (_hydroUi is not null)
                _hydroUi.ConnectionStateChanged += OnHydroUiConnection;
            if (_flydigi is not null)
                _flydigi.ConnectionStateChanged += OnFlydigiConnection;
            ShowConnectedCoolers();
        };
        Unloaded += (_, _) =>
        {
            if (_hydroUi is not null)
                _hydroUi.ConnectionStateChanged -= OnHydroUiConnection;
            if (_flydigi is not null)
                _flydigi.ConnectionStateChanged -= OnFlydigiConnection;
        };
    }

    /// <summary>A metric was switched, by the user or by <see cref="Load"/>.</summary>
    public event EventHandler? Edited;

    public void Load(OverlayMetrics metrics)
    {
        cbPreset.IsChecked = metrics.ShowPreset;
        cbCpu.IsChecked = metrics.ShowCpuRow;
        cbCpuFanRpm.IsChecked = metrics.ShowCpuFanRpm;
        cbRam.IsChecked = metrics.ShowRamRow;
        cbGpu.IsChecked = metrics.ShowGpuRow;
        cbGpuFanRpm.IsChecked = metrics.ShowGpuFanRpm;
        cbGpuHotSpot.IsChecked = metrics.ShowGpuHotSpot;
        cbGpuVoltage.IsChecked = metrics.ShowGpuVoltage;
        cbGpuLimit.IsChecked = metrics.ShowGpuLimit;
        cbVram.IsChecked = metrics.ShowVramRow;
        cbFps.IsChecked = metrics.ShowFpsCurrent;
        cbFpsLow1.IsChecked = metrics.ShowFpsOnePercentLow;
        cbFpsLow01.IsChecked = metrics.ShowFpsPointOnePercentLow;
        cbHydroUi.IsChecked = metrics.ShowHydroUi;
        cbFlydigi.IsChecked = metrics.ShowFlydigi;
        cbCpuVrm.IsChecked = metrics.ShowCpuVrm;
        cbCpuVoltage.IsChecked = metrics.ShowCpuVoltage;
        cbCpuCurrent.IsChecked = metrics.ShowCpuCurrent;
        cbGpuCurrent.IsChecked = metrics.ShowGpuCurrent;
    }

    /// <summary>The same settings with the metrics switched on here.</summary>
    public T WriteTo<T>(T settings) where T : OverlayMetrics =>
        (T)((OverlayMetrics)settings with
        {
            ShowPreset = cbPreset.IsChecked == true,
            ShowCpuRow = cbCpu.IsChecked == true,
            ShowCpuFanRpm = cbCpuFanRpm.IsChecked == true,
            ShowRamRow = cbRam.IsChecked == true,
            ShowGpuRow = cbGpu.IsChecked == true,
            ShowGpuFanRpm = cbGpuFanRpm.IsChecked == true,
            ShowGpuHotSpot = cbGpuHotSpot.IsChecked == true,
            ShowGpuVoltage = cbGpuVoltage.IsChecked == true,
            ShowGpuLimit = cbGpuLimit.IsChecked == true,
            ShowVramRow = cbVram.IsChecked == true,
            ShowFpsCurrent = cbFps.IsChecked == true,
            ShowFpsOnePercentLow = cbFpsLow1.IsChecked == true,
            ShowFpsPointOnePercentLow = cbFpsLow01.IsChecked == true,
            ShowHydroUi = cbHydroUi.IsChecked == true,
            ShowFlydigi = cbFlydigi.IsChecked == true,
            ShowCpuVrm = cbCpuVrm.IsChecked == true,
            ShowCpuVoltage = cbCpuVoltage.IsChecked == true,
            ShowCpuCurrent = cbCpuCurrent.IsChecked == true,
            ShowGpuCurrent = cbGpuCurrent.IsChecked == true,
        });

    private void Metric_Changed(object sender, RoutedEventArgs e) => Edited?.Invoke(this, EventArgs.Empty);

    private void OnHydroUiConnection(object? sender, HydroUIService.WatercoolerConnectionState e) => Dispatcher.BeginInvoke(ShowConnectedCoolers);

    private void OnFlydigiConnection(object? sender, bool e) => Dispatcher.BeginInvoke(ShowConnectedCoolers);

    private void ShowConnectedCoolers()
    {
        cbHydroUi.Visibility = Settings.Default.EnableHydroUiNavigation && _hydroUi?.IsConnected == true ? Visibility.Visible : Visibility.Collapsed;
        cbFlydigi.Visibility = Settings.Default.EnableFlydigi && _flydigi?.IsConnected == true ? Visibility.Visible : Visibility.Collapsed;
    }
}
