using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>One internal drive on the Overview page.</summary>
    public partial class DiskControl : UserControl
    {
        public DiskControl()
        {
            InitializeComponent();
        }

        public void Show(DiskReading disk)
        {
            _model.Text = disk.Volumes.Length > 0 ? $"{disk.Volumes}  {disk.Model}" : disk.Model;
            _model.ToolTip = _model.Text;
            ShowLoad(disk.Load);
            ShowHealth(disk.Health);
        }

        private void ShowLoad(DiskLoad load)
        {
            _readBar.Value = SpeedOnBar(load.ReadSpeed);
            _read.Text = FormatSpeed(load.ReadSpeed);
            _writeBar.Value = SpeedOnBar(load.WriteSpeed);
            _write.Text = FormatSpeed(load.WriteSpeed);
            _activeBar.Value = load.ActivePercent;
            _active.Text = $"{load.ActivePercent:F0}%";
        }

        private void ShowHealth(DiskHealth? health)
        {
            _details.Visibility = health is null ? Visibility.Collapsed : Visibility.Visible;
            if (health is null)
            {
                _temperature.Text = _health.Text = _written.Text = "--";
                return;
            }

            _temperature.Text = $"{health.Temperature}°C";
            _health.Text = $"{health.RemainingPercent}%";
            _health.SetResourceReference(TextBlock.ForegroundProperty,
                health.HasWarning ? "SystemFillColorCriticalBrush" : "TextFillColorPrimaryBrush");
            _written.Text = $"{health.WrittenTerabytes:F1} TB";
            _powerOn.Text = $"{health.PowerOnHours:N0} h";
            _spare.Text = $"{health.SparePercent}%";
            _unsafeShutdowns.Text = $"{health.UnsafeShutdowns:N0}";
            _mediaErrors.Text = $"{health.MediaErrors:N0}";
        }

        /// <summary>
        /// Where a speed stands from 10 KB/s to 10 GB/s, each tenfold taking the same length:
        /// everyday loads would not show on an even scale made for an NVMe drive.
        /// </summary>
        internal static double SpeedOnBar(double bytesPerSecond)
        {
            const double lowest = 1e4, tenfolds = 6;
            return bytesPerSecond <= lowest ? 0 : Math.Min(100, Math.Log10(bytesPerSecond / lowest) / tenfolds * 100);
        }

        internal static string FormatSpeed(double bytesPerSecond) => bytesPerSecond switch
        {
            >= 999.5e6 => $"{bytesPerSecond / 1e9:F2} GB/s",
            >= 9.95e6 => $"{bytesPerSecond / 1e6:F0} MB/s",
            _ => $"{bytesPerSecond / 1e6:F1} MB/s",
        };
    }
}