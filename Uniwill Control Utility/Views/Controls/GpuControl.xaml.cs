using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    public partial class GpuControl : UserControl
    {
        /// <summary>The memory clock scale without a driver's maximum: an integrated GPU runs on system memory.</summary>
        private const int SystemMemoryClockMhz = 3000;

        public GpuControl()
        {
            InitializeComponent();
        }

        public string HardwareName
        {
            get => _hardwareName.Text;
            set
            {
                _hardwareName.Text = value;
                _hardwareName.ToolTip = value;
            }
        }

        public void UpdateMetrics(HardwareMetricsSnapshot snapshot)
        {
            _gpuUsageHero.Text = snapshot.GpuUsage >= 0
                ? (snapshot.GpuUsage < 1 ? $"{snapshot.GpuUsage:F1}%" : $"{snapshot.GpuUsage}%")
                : "--";

            _gpuTempHero.Text = snapshot.GpuTemperature > 0 ? $"{snapshot.GpuTemperature}°C" : "--";
            _temperatureSeries.AddSample(snapshot.GpuTemperature);

            _gpuPowerBar.Value = snapshot.GpuPowerWatts;
            _gpuPowerLabel.Text = snapshot.GpuPowerWatts > 0 ? $"{snapshot.GpuPowerWatts}W" : "--";

            _gpuClockBar.Value = snapshot.GpuClockMhz;
            _gpuClockLabel.Text = snapshot.GpuClockMhz > 0 ? $"{snapshot.GpuClockMhz}MHz" : "--";

            _gpuMemoryClockBar.Maximum = snapshot.GpuMemoryClockMaxMhz ?? SystemMemoryClockMhz;
            _gpuMemoryClockBar.Value = snapshot.GpuMemoryClockMhz;
            _gpuMemoryClockLabel.Text = snapshot.GpuMemoryClockMhz > 0 ? $"{snapshot.GpuMemoryClockMhz}MHz" : "--";

            // Only NVIDIA's driver reports a power state.
            _powerStateRow.Height = snapshot.ActiveGpuType == ActiveGpuType.Nvidia ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            _gpuPowerStateBar.Value = snapshot.GpuPowerState is { } state ? 9 - Math.Min(state, 8) : 0;
            _gpuPowerStateLabel.Text = snapshot.GpuPowerState is null ? "--" : $"P{snapshot.GpuPowerState}";

            bool hasMemory = snapshot.GpuMemoryTotalGb > 0;
            _gpuMemoryBar.Value = hasMemory ? snapshot.GpuMemoryUsedGb / snapshot.GpuMemoryTotalGb * 100 : 0;
            _gpuMemoryLabel.Text = hasMemory ? $"{snapshot.GpuMemoryUsedGb:F1}/{snapshot.GpuMemoryTotalGb:F1} GB" : "--";

            _gpuFanBar.Value = snapshot.GpuFanSpeed;
            _gpuFanLabel.Text = snapshot.GpuFanSpeed > 0 ? $"{snapshot.GpuFanSpeed}%" : "--";
        }
    }
}
