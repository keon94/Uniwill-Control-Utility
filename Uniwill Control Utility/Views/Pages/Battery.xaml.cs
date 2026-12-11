using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Uniwill_Control_Utility.Services;
using Wpf.Ui.Abstractions.Controls;
using UCU.Contracts;
using UCU.Contracts.Capabilities;
using UCU.Core.Ec;
using UCU.Core.Power;

namespace Uniwill_Control_Utility.Views.Pages
{
    public partial class Battery : Page, INavigationAware
    {
        private const int RefreshIntervalSeconds = 5;
        private const int ApplyDelaySeconds = 2;


        private readonly IBatteryCapability? _battery;
        private readonly IEngineCapability? _engine;
        private readonly DispatcherTimer _refreshTimer = new()
        {
            Interval = TimeSpan.FromSeconds(RefreshIntervalSeconds),
            IsEnabled = false
        };
        private bool _isEcAvailable;
        private bool _isLoaded;

        // The gate/threshold/override verbs are the U-103 additions; an engine
        // installed before them answers UnsupportedVerb, and the rows hide for
        // the page's lifetime (the legacy charge-limit path is untouched).
        private bool _statusRowsSupported = true;

        // Delayed refresh timer created after each user change. Tracked as a field
        // so it can be stopped on Page_Unloaded — the NavigationView caches the page,
        // so a leaked timer would fire on the hidden page and overwrite state.
        private DispatcherTimer? _delayTimer;

     public Battery()
        {
            InitializeComponent();
            FillChargeLimitChoices();
            FillUsbCPriorityChoices();

            _refreshTimer.Tick += OnRefreshTimerTick;

            _battery = App.GetService<IBatteryCapability>();
            _engine = App.GetService<IEngineCapability>();

            // No engine round trip here: a constructor runs on the UI thread and the
            // hardware probe can wait for a starting service. OnNavigatedToAsync does it.
        }

      /// <inheritdoc />
        /// Only fires on the very first navigation (page creation).
        public async Task OnNavigatedToAsync()
        {
            if (_battery is not null && _engine is not null)
            {
                try
                {
                    _isEcAvailable = await _engine.IsHardwareAvailableAsync().ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Battery] Failed to initialise the EC probe: {ex.Message}");
                    _isEcAvailable = false;
                }
            }

            await SyncFromEcAndStartTimerAsync().ConfigureAwait(true);
        }

        /// <inheritdoc />
        public async Task OnNavigatedFromAsync()
        {
            _refreshTimer.IsEnabled = false;
            _delayTimer?.Stop();
            _delayTimer = null;
            _isLoaded = false;
        }

       private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_isEcAvailable)
            {
                BatteryAvailable.Visibility = Visibility.Collapsed;
                BatteryUnavailable.Visibility = Visibility.Visible;
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            _refreshTimer.IsEnabled = false;
            _delayTimer?.Stop();
            _delayTimer = null;
            _isLoaded = false;
        }

        /// <summary>
        /// Shows the saved charge limit and starts the refresh timer. The pickers show the
        /// owner's limit, not the EC's mode: for a limit between the firmware's 60 / 80 /
        /// 100 % the engine switches modes, so the mode is not the limit.
        /// </summary>
        private async Task SyncFromEcAndStartTimerAsync()
        {
            if (!_isEcAvailable)
            {
                BatteryAvailable.Visibility = Visibility.Collapsed;
                BatteryUnavailable.Visibility = Visibility.Visible;
                return;
            }

            BatteryAvailable.Visibility = Visibility.Visible;
            BatteryUnavailable.Visibility = Visibility.Collapsed;

            ShowChargeLimit(ChargeLimitSettings.Current);
            SelectByTag(cbUsbCPriority, UsbCPowerPrioritySettings.Current);

            // Sync UI and restart timer.
            await RefreshAllAsync().ConfigureAwait(true);
            _refreshTimer.IsEnabled = true;
            _isLoaded = true;
        }

        private void FillChargeLimitChoices()
        {
            foreach (int percent in ChargeLimit.Choices)
                cbChargingLimit.Items.Add(new ComboBoxItem { Content = $"{percent}%", Tag = percent });

            foreach (int delta in ChargeLimit.RestartDeltaChoices)
                cbRestartDelta.Items.Add(new ComboBoxItem { Content = $"{delta}%", Tag = delta });
        }

        /// <summary>Selects the limit in both pickers without treating it as an edit.</summary>
        private void ShowChargeLimit(ChargeLimit limit)
        {
            cbChargingLimit.SelectionChanged -= ChargeLimit_SelectionChanged;
            cbRestartDelta.SelectionChanged -= ChargeLimit_SelectionChanged;
            try
            {
                SelectByTag(cbChargingLimit, limit.TargetPercent);
                SelectByTag(cbRestartDelta, limit.RestartDelta);
            }
            finally
            {
                cbChargingLimit.SelectionChanged += ChargeLimit_SelectionChanged;
                cbRestartDelta.SelectionChanged += ChargeLimit_SelectionChanged;
            }

            tbChargeLimit.Text = $"{limit.TargetPercent}%";

            // The firmware's own limits restart charging where the firmware decides; the
            // greyed-out card says so on hover.
            bool firmwareLimit = ChargeLimitPolicy.FirmwareModeFor(limit.TargetPercent) is not null;
            RestartDeltaCard.IsEnabled = !firmwareLimit;
            RestartDeltaCard.ToolTip = firmwareLimit
                ? LocalizationService.Format(
                    "{0}% is one of the firmware's own limits: the firmware decides where charging restarts. The hysteresis applies to the limits in between (65, 70, 75, 85, 90, 95%).", limit.TargetPercent)
                : null;
        }

        private void FillUsbCPriorityChoices()
        {
            cbUsbCPriority.Items.Add(new ComboBoxItem { Content = "Firmware's choice", Tag = UsbCPowerPrioritySettings.FirmwareChoice });
            cbUsbCPriority.Items.Add(new ComboBoxItem { Content = "Battery charging", Tag = UsbCPowerPrioritySettings.Charging });
            cbUsbCPriority.Items.Add(new ComboBoxItem { Content = "Performance", Tag = UsbCPowerPrioritySettings.Performance });
        }

        /// <summary>
        /// Saves and sends the owner's pick. Going back to the firmware's choice writes nothing:
        /// the bit stays as last set until the firmware resets it (a restart).
        /// </summary>
        private async void UsbCPriority_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded || cbUsbCPriority.SelectedItem is not ComboBoxItem { Tag: int choice })
                return;

            try
            {
                UsbCPowerPrioritySettings.Save(choice);
                await UsbCPowerPrioritySettings.ApplyAsync(_battery!).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery] USB-C power priority apply failed: {ex.Message}");
            }
        }

        private static void SelectByTag(ComboBox box, int value)
        {
            foreach (ComboBoxItem item in box.Items)
            {
                if (item.Tag is int tag && tag == value)
                {
                    box.SelectedItem = item;
                    return;
                }
            }
        }

        private async void ChargeLimit_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded
                || cbChargingLimit.SelectedItem is not ComboBoxItem { Tag: int target }
                || cbRestartDelta.SelectedItem is not ComboBoxItem { Tag: int delta })
            {
                return;
            }

            var limit = new ChargeLimit(target, delta);
            try
            {
                ChargeLimitSettings.Save(limit);
                ShowChargeLimit(limit);
                await ChargeLimitSettings.ApplyAsync(_battery!).ConfigureAwait(true);
                Debug.WriteLine($"[Battery] Applied charge limit {target} % (recharge below {target - delta} %)");

                // Delay refresh to let the EC process the change (timer auto-starts and self-stops in callback).
                _delayTimer?.Stop(); // Cancel any pending delay from a previous change
                _delayTimer = new DispatcherTimer(TimeSpan.FromSeconds(ApplyDelaySeconds), DispatcherPriority.Normal, (s, e) =>
                {
                    _ = RefreshAllAsync();
                    ((DispatcherTimer)s!).Stop();
                    _delayTimer = null;
                }, Dispatcher);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery] Failed to apply the charge limit: {ex.Message}");
            }
        }

        private async void OnRefreshTimerTick(object? sender, EventArgs e)
        {
            // Skip polling when the app is minimized.
            if (Application.Current.MainWindow?.WindowState == WindowState.Minimized)
                return;

            await RefreshAllAsync().ConfigureAwait(true);
        }

        private async void btnRefresh_Click(object sender, RoutedEventArgs e)
        {
            await RefreshAllAsync().ConfigureAwait(true);
        }

        /// <summary>Refreshes the status rows and the telemetry.</summary>
        private async Task RefreshAllAsync()
        {
            if (_battery is null) return;

            await RefreshStatusRowsAsync().ConfigureAwait(true);
            await RefreshTelemetryAsync().ConfigureAwait(true);
        }

        /// <summary>
        /// Live state rows (U-103): the charge gate (the EC's own gating bit,
        /// 0x0742!bit4), the threshold pair the current mode implies (derived —
        /// this chassis family exposes no threshold registers, field probe
        /// 2026-10-30), and the platform-override notice (0x0770 != 0xFF).
        /// Rides the page's 5-second poll. A pre-U-103 engine answers the new
        /// verbs with UnsupportedVerb; the rows then hide for the session —
        /// the legacy charging-limit path keeps working untouched.
        /// </summary>
        private async Task RefreshStatusRowsAsync()
        {
            if (_battery is null || !_statusRowsSupported)
                return;

            try
            {
                bool gateActive = await _battery.GetGateStatusAsync().ConfigureAwait(true);
                BatteryThresholdsDto thresholds = await _battery.GetThresholdsAsync().ConfigureAwait(true);

                Application.Current.Dispatcher.Invoke(() =>
                {
                    tbChargeGate.Text = gateActive
                        ? LocalizationService.Get("Active")
                        : LocalizationService.Get("Idle");
                    tbChargeThresholds.Text = LocalizationService.Format(
                        "up to {0} %, restart at {1} %", thresholds.UpPercent, thresholds.DownPercent);
                });
            }
            catch (EngineException ex) when (ex.Code == EngineErrorCode.UnsupportedVerb)
            {
                // Engine older than the status verbs: hide the rows, keep the page.
                _statusRowsSupported = false;
                Application.Current.Dispatcher.Invoke(() =>
                {
                    ChargeThresholdsRow.Visibility = Visibility.Collapsed;
                    ChargeGateRow.Visibility = Visibility.Collapsed;
                });
                Debug.WriteLine("[Battery] Engine lacks the battery status verbs; status rows hidden");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery] Failed to read battery status rows: {ex.Message}");
            }
        }

        private async Task RefreshTelemetryAsync()
        {
            if (_battery is null) return;

            try
            {
                BatteryTelemetryDto? telemetry = await _battery.GetTelemetryAsync().ConfigureAwait(true);
                if (telemetry is not null)
                    Application.Current.Dispatcher.Invoke(() => UpdateTelemetryUi(telemetry));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery] Failed to read telemetry: {ex.Message}");
            }
        }

        private void UpdateTelemetryUi(BatteryTelemetryDto telemetry)
        {
            // The line from this reading; which charger from the power-source monitor's events.
            PowerSourceKind source = !telemetry.IsAcPowered ? PowerSourceKind.Battery
                : PowerSource.LastKnown() == PowerSourceKind.UsbC ? PowerSourceKind.UsbC
                : PowerSourceKind.Ac;
            (iconPowerSource.Glyph, tbPowerSource.Text) = source switch
            {
                PowerSourceKind.Battery => ("\xF2BF", LocalizationService.Get("Battery")),     // battery
                PowerSourceKind.UsbC => ("\xE88E", LocalizationService.Get("USB-C Power")),   // USB
                _ => ("\xE9A3", LocalizationService.Get("AC Power")),                          // plug
            };

            // The XAML "N/A" defaults get localized at page load; the refresh timer
            // must look the placeholder up too, or it reverts them to English.
            string na = LocalizationService.Get("N/A");
            tbStateOfCharge.Text = telemetry.StateOfCharge >= 0 ? $"{telemetry.StateOfCharge}%" : na;
            tbHealth.Text = telemetry.HealthPercent > 0 ? $"{telemetry.HealthPercent}%" : na;
            tbTemperature.Text = telemetry.TemperatureC >= 0 ? $"{telemetry.TemperatureC} °C" : na;
            tbCycleCount.Text = telemetry.CycleCount >= 0 ? telemetry.CycleCount.ToString() : na;
            tbVoltage.Text = telemetry.PresentVoltageMv > 0 ? $"{telemetry.PresentVoltageMv} mV" : na;
            int chargeRate = telemetry.ChargeRateMa;
            double chargeWatts = Math.Abs(chargeRate * (double)telemetry.PresentVoltageMv / 1_000_000.0);
            tbChargeRate.Text = $"{chargeRate} mA ({chargeWatts:F1} W)";
        }
    }
}
