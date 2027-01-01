using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Serilog;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>A Settings row that restarts one of the laptop's GPUs (<see cref="GpuReset"/>).</summary>
    public partial class GpuResetRow : UserControl
    {
        // Named as LocalizationService translates them.
        public static readonly DependencyProperty HeaderProperty =
            DependencyProperty.Register(nameof(Header), typeof(string), typeof(GpuResetRow), new PropertyMetadata(""));

        public static readonly DependencyProperty MessageProperty =
            DependencyProperty.Register(nameof(Message), typeof(string), typeof(GpuResetRow), new PropertyMetadata(""));

        private readonly GpuReset? _reset = App.GetService<GpuReset>();
        private bool _running;

        public GpuResetRow()
        {
            InitializeComponent();
            Loaded += async (_, _) => await RefreshAsync(_reset);
        }

        public LaptopGpu Gpu { get; set; }

        public string Header
        {
            get => (string)GetValue(HeaderProperty);
            set => SetValue(HeaderProperty, value);
        }

        public string Message
        {
            get => (string)GetValue(MessageProperty);
            set => SetValue(MessageProperty, value);
        }

        /// <summary>Gray without that GPU, or an engine to restart it.</summary>
        internal async Task RefreshAsync(GpuReset? reset)
        {
            bool available = false;
            try
            {
                available = reset is not null && await reset.IsAvailableAsync(Gpu);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "[GpuReset] could not read the state of the {Gpu} GPU", Gpu);
            }

            IsEnabled = available || _running;
        }

        private async void btnReset_Click(object sender, RoutedEventArgs e)
        {
            string warning = Gpu == LaptopGpu.Dedicated
                ? LocalizationService.Get("The screen may go black for some seconds, and games and other programs that use the GPU will close. WSL loses the GPU until WSL restarts.")
                : LocalizationService.Get("This GPU drives the laptop's screen, which goes black for some seconds. Save your work first: if the picture does not come back within a minute, hold the power button to turn the laptop off.");

            MessageBoxResult answer = MessageBox.Show(Window.GetWindow(this)!, warning, $"{Header}?",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes && _reset is not null)
                await ResetAsync(_reset);
        }

        internal async Task ResetAsync(GpuReset reset)
        {
            _running = true;
            btnReset.IsEnabled = false;
            ShowStatus(LocalizationService.Get("Resetting the GPU…"));
            try
            {
                Log.Information("[GpuReset] restarting the {Gpu} GPU", Gpu);
                bool ran = await reset.RunAsync(Gpu, () => ShowStatus(LocalizationService.Get("The GPU is back. Applying the preset again…")));
                ShowStatus(ran
                    ? LocalizationService.Get("The GPU was reset.")
                    : LocalizationService.Get("Another reset is still running."));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[GpuReset] the {Gpu} GPU was not reset", Gpu);
                ShowStatus(LocalizationService.Format("The GPU could not be reset: {0}. If it stays stuck, restart Windows.", ex.Message.TrimEnd('.')));
            }
            finally
            {
                _running = false;
                btnReset.IsEnabled = true;
            }

            await RefreshAsync(reset);
        }

        private void ShowStatus(string status)
        {
            lblStatus.Text = status;
            lblStatus.Visibility = Visibility.Visible;
        }
    }
}