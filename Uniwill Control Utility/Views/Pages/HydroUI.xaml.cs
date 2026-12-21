using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// Interaction logic for HydroUI page.
    /// Provides pump voltage, fan speed, and RGB lighting controls for LCT water coolers.
    /// </summary>
    public partial class HydroUI : Page
    {
        private HydroUIService? _hydroUIService;
        private DeviceApplier? _deviceApplier;
        private string? _selectedDeviceAddress;
        private bool _isInitialized;
        private Wpf.Ui.Controls.Snackbar? _adaptiveSnackbar;

        // Glow pulse timer fields
        private System.Threading.Timer? _glowPulseTimer;
        private bool _glowPulseDirection;
        private volatile bool _glowActive;
        private int _glowTickPending;

        // Temperature update timer
        private System.Threading.Timer? _tempUpdateTimer;

        // What the page shows and edits. Nothing of it runs or is saved until Apply; Undo goes
        // back to the settings it started from.
        private WaterCoolerSettings _draft = new();
        private WaterCoolerSettings _applied = new();
        private readonly List<CurveProfileRename> _renames = new();

        /// <summary>True while the page fills its own controls, so their events are not the user's.</summary>
        private bool _showing = true;

        private const int MaxHysteresisC = 30;
        private const int MaxDwellSeconds = 600;

        public HydroUI()
        {
            InitializeComponent();
            InitializePage();
            Loaded += Watercooler_Loaded;
            IsVisibleChanged += Watercooler_IsVisibleChanged;
        }

        private void InitializePage()
        {
            if (_isInitialized) return;
            _isInitialized = true;

            try
            {
                _hydroUIService = App.GetService<HydroUIService>();
                if (_hydroUIService == null)
                {
                    MessageBox.Show(
                        "HydroUI service is not available.\nPlease restart the application.",
                        "Service Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                // Subscribe to service events so the page responds to connection changes
                // even before it's navigated to (e.g., auto-connect at startup).
                _hydroUIService.ConnectionStateChanged += OnConnectionStateChanged;
                _hydroUIService.StatusChanged += OnStatusChanged;
                _hydroUIService.FlowStatusChanged += OnFlowStatusChanged;
                _hydroUIService.FirmwareVersionReceived += OnFirmwareVersionReceived;
                _hydroUIService.SettingsChanged += OnWaterCoolerSettingsChanged;

                // Get DeviceApplier for centralized device commands and override management
                _deviceApplier = App.GetService<DeviceApplier>();

                // Subscribe to DeviceApplier events early so the page responds to override
                // state changes even before it's navigated to (e.g., auto-start at startup).
                if (_deviceApplier != null)
                {
                    _deviceApplier.WatercoolerOverrideChanged += OnWatercoolerOverrideChanged;
                    _deviceApplier.WatercoolerPresetApplied += OnWatercoolerPresetApplied;
                }

                LoadSettings();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to initialize watercooler page: {ex.Message}",
                    "Initialization Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void Watercooler_Loaded(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService == null) return;

            // Service event subscriptions are in InitializePage() (constructor) so they're
            // active even before the first navigation. No need to subscribe here.

            // Apply current override state (may already be overridden from startup or Adaptive page).
            // DeviceApplier event subscription is done in InitializePage() so we receive events
            // even before this page is navigated to.
            bool isOverridden = _deviceApplier?.IsWatercoolerOverridden == true;
            ApplyOverrideState(isOverridden);

            // If override is active, sync UI from the last-applied preset.
            if (isOverridden && _deviceApplier?.LastAppliedWatercoolerPreset is { } preset)
            {
                SyncUiFromPreset(preset);
            }

            // Reflect current connection state if already connected
            if (_hydroUIService.IsConnected)
            {
                OnConnectionStateChanged(null, HydroUIService.WatercoolerConnectionState.Connected);
            }
        }

       /// <summary>
        /// Re-syncs UI state on every navigation back to this page.
        /// Page.Loaded only fires once (WPF-UI caches scoped page instances),
        /// so IsVisibleChanged is the reliable hook for per-navigation logic.
        /// </summary>
        private void Watercooler_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!this.IsVisible || _hydroUIService == null) return;

            // Re-sync connection state in case it changed while this page was hidden.
            // The event-driven OnConnectionStateChanged handles live changes, but if
            // a state transition occurred and completed while we were away, we need
            // to reflect the current state on return.
            if (_hydroUIService.IsConnected)
            {
                OnConnectionStateChanged(null, HydroUIService.WatercoolerConnectionState.Connected);
                // Also re-sync the current flow status in case it changed while away.
                UpdateFlowStatusUi(_hydroUIService.FlowStatus);

                // Re-sync firmware version — the query may have completed before this
                // page was first navigated to, so the event was missed.
                if (_hydroUIService.FirmwareVersion is string version)
                    OnFirmwareVersionReceived(null, version);
            }
            else
            {
                OnConnectionStateChanged(null, HydroUIService.WatercoolerConnectionState.Disconnected);
            }

            // Re-apply override state (Adaptive Mode may have been toggled while away)
            bool isOverridden = _deviceApplier?.IsWatercoolerOverridden == true;
            ApplyOverrideState(isOverridden);

            if (isOverridden && _deviceApplier?.LastAppliedWatercoolerPreset is { } preset)
            {
                SyncUiFromPreset(preset);
            }
        }

        private void LoadSettings()
        {
            if (_hydroUIService == null) return;

            var settings = _hydroUIService.GetSettings();

            // Restore auto-connect toggle
            tsAutoConnect.IsChecked = settings.AutoConnect;

            // Check if the service is already connected (e.g., via auto-connect on startup)
            if (_hydroUIService.IsConnected)
            {
                _selectedDeviceAddress = settings.LastDeviceAddress;
                OnConnectionStateChanged(null, HydroUIService.WatercoolerConnectionState.Connected);
            }
            else
            {
                // Pre-populate from last known device so Connect/Disconnect works without re-scanning
                if (!string.IsNullOrEmpty(settings.LastDeviceAddress))
                    _selectedDeviceAddress = settings.LastDeviceAddress;

                SetControlsEnabled(false);
            }

            LoadDraft();
        }

        private static int GetPumpVoltageIndex(PumpVoltage voltage) => voltage switch
        {
            PumpVoltage.Off => 0,
            PumpVoltage.V7 => 1,
            PumpVoltage.V8 => 2,
            PumpVoltage.V11 => 3,
            _ => 0
        };

        private static int GetFanSpeedIndex(FanSpeed speed) => speed switch
        {
            FanSpeed.Off => 0,
            FanSpeed.Percent25 => 1,
            FanSpeed.Percent50 => 2,
            FanSpeed.Percent75 => 3,
            FanSpeed.Percent90 => 4,
            FanSpeed.Percent95 => 5,
            FanSpeed.Percent100 => 6,
            _ => 0
        };

        private static int GetRgbModeIndex(RgbState mode) => mode switch
        {
            RgbState.Static => 0,
            RgbState.Breathe => 1,
            RgbState.Colorful => 2,
            RgbState.BreatheColor => 3,
            _ => 0
        };

        private static int GetRgbColorIndex(RgbColor color) => color switch
        {
            RgbColor.Red => 0,
            RgbColor.Green => 1,
            RgbColor.Blue => 2,
            RgbColor.White => 3,
            _ => 0
        };

        private PumpVoltage GetSelectedPumpVoltage()
        {
            return (cbxPumpVoltage.SelectedIndex + 1) switch
            {
                1 => PumpVoltage.Off,
                2 => PumpVoltage.V7,
                3 => PumpVoltage.V8,
                _ => PumpVoltage.V11
            };
        }

        private FanSpeed GetSelectedFanSpeed()
        {
            return (cbxFanSpeed.SelectedIndex + 1) switch
            {
                1 => FanSpeed.Off,
                2 => FanSpeed.Percent25,
                3 => FanSpeed.Percent50,
                4 => FanSpeed.Percent75,
                5 => FanSpeed.Percent90,
                6 => FanSpeed.Percent95,
                _ => FanSpeed.Percent100
            };
        }

        private RgbState GetSelectedRgbMode()
        {
            // ComboBox indices: 0=Static, 1=Breathe, 2=Colorful, 3=Breathe Color
            return cbxRgbMode.SelectedIndex switch
            {
                0 => RgbState.Static,
                1 => RgbState.Breathe,
                2 => RgbState.Colorful,
                3 => RgbState.BreatheColor,
                _ => RgbState.Static
            };
        }

        private RgbColor GetSelectedRgbColor()
        {
            return (cbxRgbColor.SelectedIndex + 1) switch
            {
                1 => RgbColor.Red,
                2 => RgbColor.Green,
                3 => RgbColor.Blue,
                _ => RgbColor.White
            };
        }

        private void SetControlsEnabled(bool enabled)
        {
            spControls.IsEnabled = enabled;
        }

        #region Device Discovery & Connection

        private async void btnScan_Click(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService == null) return;

            btnScan.IsEnabled = false;
            cbxDevices.Items.Clear();

            try
            {
                var devices = await _hydroUIService.DiscoverDevicesAsync(10000);

                foreach (var device in devices)
                    cbxDevices.Items.Add(device);

                if (cbxDevices.Items.Count > 0)
                    cbxDevices.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Scan failed: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                btnScan.IsEnabled = true;
            }
        }

        private void cbxDevices_SelectionChanged(object sender, EventArgs e)
        {
            if (cbxDevices.SelectedItem is WaterCoolerDeviceInfo device)
            {
                _selectedDeviceAddress = device.Address;
                btnConnect.IsEnabled = _hydroUIService == null || !_hydroUIService.IsConnected;
            }
        }

        private async void btnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService == null || _selectedDeviceAddress == null) return;

            btnConnect.IsEnabled = false;
            btnConnect.Content = LocalizationService.Get("Connecting...");

            var connected = await _hydroUIService.ConnectAsync(_selectedDeviceAddress);

            if (connected)
            {
                // Pause after connection for device BLE stack to stabilize.
                await Task.Delay(500);

                // Restore saved settings to device (skip if Adaptive Mode is overriding)
                if (_deviceApplier?.IsWatercoolerOverridden != true)
                {
                    await ReapplyUserSettingsAsync();
                }
            }
            else
            {
                btnConnect.Content = LocalizationService.Get("Connect");
                btnConnect.IsEnabled = true;
            }
        }

        private async void btnDisconnect_Click(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService == null) return;

            _hydroUIService.SetUserDisconnected();
            await _hydroUIService.DisconnectAsync();
            SetControlsEnabled(false);
        }

        #endregion

        #region Control Handlers

        private void cbxPumpVoltage_SelectionChanged(object sender, EventArgs e) =>
            ChangeDraft(draft => draft.PumpVoltage = GetSelectedPumpVoltage().ToString());

        private void cbxFanSpeed_SelectionChanged(object sender, EventArgs e) =>
            ChangeDraft(draft => draft.FanSpeed = GetSelectedFanSpeed().ToString());

        private void cbxRgbMode_SelectionChanged(object sender, EventArgs e)
        {
            UpdateRgbColorVisibility();
            ChangeDraft(draft => draft.RgbMode = GetSelectedRgbMode().ToString());
        }

        /// <summary>Show the color row (and divider) only for modes that accept a custom color (Static, Breathe).</summary>
        private void UpdateRgbColorVisibility()
        {
            // Static=0, Breathe=1 accept color; Colorful=2, BreatheColor=3 do not
            bool showColor = cbxRgbMode.SelectedIndex is 0 or 1;
            RgbDivider.Visibility = showColor ? Visibility.Visible : Visibility.Collapsed;
            RgbColorRow.Visibility = showColor ? Visibility.Visible : Visibility.Collapsed;
        }

        private void cbxRgbColor_SelectionChanged(object sender, EventArgs e) =>
            ChangeDraft(draft => draft.RgbColor = GetSelectedRgbColor().ToString());

        private void tsRgbEnabled_Checked(object sender, RoutedEventArgs e) => SwitchRgb(true);

        private void tsRgbEnabled_Unchecked(object sender, RoutedEventArgs e) => SwitchRgb(false);

        private void SwitchRgb(bool on)
        {
            RgbCardExpander.IsExpanded = on;
            ChangeDraft(draft =>
            {
                draft.RgbEnabled = on;
                draft.RgbMode = GetSelectedRgbMode().ToString(); // a stored "Off" shows as the first mode
            });
        }

        private void tsAutoConnect_Checked(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService != null)
                _hydroUIService.UpdateAutoConnect(true);
        }

        private void tsAutoConnect_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService != null)
                _hydroUIService.UpdateAutoConnect(false);
        }

        #region Smart Mode Handlers

        private void tsSmartMode_Checked(object sender, RoutedEventArgs e) =>
            ChangeDraft(draft => draft.SmartModeEnabled = true);

        private void tsSmartMode_Unchecked(object sender, RoutedEventArgs e) =>
            ChangeDraft(draft => draft.SmartModeEnabled = false);

        private void cbxSmartModeTempSource_SelectionChanged(object sender, EventArgs e) =>
            ChangeDraft(draft => draft.SmartModeTempSource = cbxSmartModeTempSource.SelectedIndex switch
            {
                1 => "cpu",
                2 => "gpu",
                _ => "max"
            });

        private void SmartModeCurveEditor_CurveChanged(object? sender, EventArgs e) =>
            ChangeDraft(draft => draft.EditSmartModeCurve(SmartModeCurveEditor.GetCurve()));

        private void SmartModeCurvePicker_ProfileSelected(object? sender, string name) =>
            ChangeCurveProfiles(draft => draft.SelectSmartModeCurve(name));

        /// <summary>A new profile starts as a copy of the curve shown.</summary>
        private void SmartModeCurvePicker_ProfileAdded(object? sender, string name) =>
            ChangeCurveProfiles(draft => draft.AddSmartModeCurve(name, SmartModeCurveEditor.GetCurve()));

        private void SmartModeCurvePicker_ProfileRenamed(object? sender, CurveProfileRename rename)
        {
            _renames.Add(rename);
            ChangeCurveProfiles(draft => draft.RenameSmartModeCurve(rename.From, rename.To));
        }

        private void SmartModeCurvePicker_ProfileDeleted(object? sender, string name) =>
            ChangeCurveProfiles(draft => draft.RemoveSmartModeCurve(name));

        private void ChangeCurveProfiles(Action<WaterCoolerSettings> change)
        {
            ChangeDraft(change);
            ShowSmartModeCurve();
        }

        private void tbSmartModeHysteresis_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (int.TryParse(tbSmartModeHysteresis.Text, out int degrees))
                ChangeDraft(draft => draft.SmartModeHysteresis = Math.Clamp(degrees, 0, MaxHysteresisC));
        }

        private void tbSmartModeDwell_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (int.TryParse(tbSmartModeDwell.Text, out int seconds))
                ChangeDraft(draft => draft.SmartModeDwellSeconds = Math.Clamp(seconds, 0, MaxDwellSeconds));
        }

        /// <summary>Blank or out-of-range text gives way to the value the page took from it.</summary>
        private void tbSmartModeTiming_LostFocus(object sender, RoutedEventArgs e) => ShowSmartModeTiming();

        private void tsSmartModeTemperatureRgb_Checked(object sender, RoutedEventArgs e) =>
            ChangeDraft(draft => draft.SmartModeTemperatureRgb = true);

        private void tsSmartModeTemperatureRgb_Unchecked(object sender, RoutedEventArgs e) =>
            ChangeDraft(draft => draft.SmartModeTemperatureRgb = false);

        private void TextBox_NumericOnly(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !Regex.IsMatch(e.Text, @"^\d+$");
        }

        #endregion

        #region Draft, Apply and Undo

        private void ChangeDraft(Action<WaterCoolerSettings> change)
        {
            if (_showing) return;
            change(_draft);
            ShowPending();
        }

        /// <summary>Starts over from the settings in use, dropping what was not applied.</summary>
        private void LoadDraft()
        {
            if (_hydroUIService == null) return;
            _applied = _hydroUIService.GetSettings().CopyPageSettings();
            _draft = _applied.CopyPageSettings();
            _renames.Clear();
            ShowDraft();
        }

        private void ShowDraft()
        {
            _showing = true;
            try
            {
                cbxPumpVoltage.SelectedIndex = GetPumpVoltageIndex(_draft.GetPumpVoltage());
                cbxFanSpeed.SelectedIndex = GetFanSpeedIndex(_draft.GetFanSpeed());
                ShowRgb(_draft.RgbEnabled, _draft.GetRgbMode(), _draft.GetRgbColor());

                tsSmartMode.IsChecked = _draft.SmartModeEnabled;
                cbxSmartModeTempSource.SelectedIndex = _draft.SmartModeTempSource switch
                {
                    "cpu" => 1,
                    "gpu" => 2,
                    _ => 0
                };
                ShowSmartModeCurve();
                ShowSmartModeTiming();
                tsSmartModeTemperatureRgb.IsChecked = _draft.SmartModeTemperatureRgb;
            }
            finally
            {
                _showing = false;
            }
            ShowPending();
        }

        private void ShowRgb(bool enabled, RgbState mode, RgbColor color)
        {
            tsRgbEnabled.IsChecked = enabled && mode != RgbState.Off;
            cbxRgbMode.SelectedIndex = GetRgbModeIndex(mode);
            cbxRgbColor.SelectedIndex = GetRgbColorIndex(color);
            UpdateRgbColorVisibility();
            RgbCardExpander.IsExpanded = tsRgbEnabled.IsChecked == true;
        }

        private void ShowSmartModeCurve()
        {
            bool isDefault = _draft.SmartModeCurveProfile == WaterCoolerSettings.DefaultCurveProfile;

            SmartModeCurvePicker.Show(
                new[] { WaterCoolerSettings.DefaultCurveProfile },
                _draft.SmartModeCurveProfiles.Select(p => p.Name),
                _draft.SmartModeCurveProfile);
            SmartModeCurveEditor.SetCurve(_draft.GetSmartModeCurve());
            SmartModeCurveEditor.IsReadOnly = isDefault;
            SmartModeCurveDragHint.Visibility = isDefault ? Visibility.Collapsed : Visibility.Visible;
            SmartModeCurveDefaultHint.Visibility = isDefault ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowSmartModeTiming()
        {
            tbSmartModeHysteresis.Text = _draft.SmartModeHysteresis.ToString();
            tbSmartModeDwell.Text = _draft.SmartModeDwellSeconds.ToString();
        }

        /// <summary>The cards that fit the draft, and whether there is anything to apply or undo.</summary>
        private void ShowPending()
        {
            // Smart Mode sets the pump and fan itself and, with its RGB option, the lights too.
            PumpVoltageCard.Visibility = FanSpeedCard.Visibility =
                _draft.SmartModeEnabled ? Visibility.Collapsed : Visibility.Visible;
            RgbCardExpander.Visibility = _draft.SmartModeTemperatureRgb ? Visibility.Collapsed : Visibility.Visible;

            btnApply.IsEnabled = btnUndo.IsEnabled = !_draft.HasSamePageSettings(_applied);
        }

        private void btnUndo_Click(object sender, RoutedEventArgs e) => LoadDraft();

        private async void btnApply_Click(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService == null) return;

            WaterCoolerSettings before = _applied;
            _applied = _draft.CopyPageSettings();
            _hydroUIService.GetSettings().TakePageSettings(_applied);
            _hydroUIService.SaveSettings();

            foreach (CurveProfileRename rename in _renames)
                PresetCurves.RenameCoolingCurve(rename.From, rename.To);
            _renames.Clear();

            ShowPending();
            await RunAppliedAsync(before);
        }

        /// <summary>
        /// Brings the cooler to the applied settings, writing only what changed. A running Smart
        /// Mode reads its settings on every tick, so a new curve needs nothing more.
        /// </summary>
        private async Task RunAppliedAsync(WaterCoolerSettings before)
        {
            if (_hydroUIService == null || _deviceApplier == null || !_hydroUIService.IsConnected) return;

            PumpVoltage? pump = null;
            FanSpeed? fan = null;
            if (_applied.SmartModeEnabled)
            {
                _hydroUIService.StartSmartMode();
            }
            else
            {
                if (_applied.PumpVoltage != before.PumpVoltage)
                    pump = _applied.GetPumpVoltage();
                if (_applied.FanSpeed != before.FanSpeed)
                    fan = _applied.GetFanSpeed();

                if (before.SmartModeEnabled)
                {
                    // Off is not sent: the cooler then keeps the last speeds Smart Mode set.
                    _hydroUIService.StopSmartMode();
                    pump ??= _applied.GetPumpVoltage() is var voltage and not PumpVoltage.Off ? voltage : null;
                    fan ??= _applied.GetFanSpeed() is var speed and not FanSpeed.Off ? speed : null;
                }
            }

            bool lightsChanged = before.SmartModeTemperatureRgb
                || (_applied.RgbEnabled, _applied.RgbMode, _applied.RgbColor) != (before.RgbEnabled, before.RgbMode, before.RgbColor);
            RgbState? lights = null;
            if (lightsChanged && !_applied.SmartModeTemperatureRgb)
                lights = _applied.RgbEnabled ? _applied.GetRgbMode() : RgbState.Off;

            await _deviceApplier.ApplyWatercoolerAsync(pump, fan, lights, _applied.GetRgbColor());
        }

        #endregion

        #endregion

        #region Event Handlers

        private void OnConnectionStateChanged(object? sender, HydroUIService.WatercoolerConnectionState state)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                switch (state)
                {
                    case HydroUIService.WatercoolerConnectionState.Connected:
                        spConnectedState.Visibility = Visibility.Visible;
                        spDisconnectedState.Visibility = Visibility.Collapsed;
                        SetControlsEnabled(true);
                        spControls.Visibility = Visibility.Visible;

                        // Update device image based on detected model
                        UpdateDeviceImage();

                        // Start glow effect on connect
                        StartGlowPulse();
                        ApplyAccentGlow();

                        // Start temperature update timer
                        _tempUpdateTimer = new System.Threading.Timer(_ =>
                        {
                            try
                            {
                                Application.Current.Dispatcher.Invoke(() =>
                                {
                                    var provider = new FlydigiTemperatureProvider();
                                    tbCpuTemp.Text = provider.GetCpuTemperature()?.ToString("F0") + "°C" ?? "--";
                                    tbGpuTemp.Text = provider.GetGpuTemperature()?.ToString("F0") + "°C" ?? "--";
                                    provider.Dispose();
                                });
                            }
                            catch { /* temperature unavailable */ }
                        }, null, TimeSpan.Zero, TimeSpan.FromSeconds(2));

                        // Update page title with detected device name
                        if (_hydroUIService?.ConnectedDeviceName != null
                            && !string.IsNullOrEmpty(_hydroUIService.ConnectedDeviceName))
                        {
                            tbPageTitle.Text = $"{_hydroUIService.ConnectedDeviceName} Control";
                        }

                        // Restart Smart Mode if it was enabled
                        var settings = _hydroUIService?.GetSettings();
                        if (settings?.SmartModeEnabled == true)
                        {
                            _hydroUIService.StartSmartMode();
                        }

                        // Show bottom bar on connect
                        bottomBar.Visibility = Visibility.Visible;

                        // Reset standby button state
                        UpdateStandbyButton(false);

                        // Re-sync flow status from service — it may already be in a
                        // non-Off state if Smart Mode restarted and turned the pump on.
                        UpdateFlowStatusUi(_hydroUIService.FlowStatus);
                        break;

                    case HydroUIService.WatercoolerConnectionState.Disconnected:
                        // Reset flow status UI to Off on disconnect so the card doesn't
                        // show stale state from the previous connection.
                        UpdateFlowStatusUi(FlowStatus.Off);

                        spConnectedState.Visibility = Visibility.Collapsed;
                        spDisconnectedState.Visibility = Visibility.Visible;
                        btnConnect.Content = LocalizationService.Get("Connect");
                        btnConnect.IsEnabled = _selectedDeviceAddress != null;
                        SetControlsEnabled(false);
                        spControls.Visibility = Visibility.Collapsed;

                        // Stop glow effect on disconnect
                        StopGlowPulse();

                        // Stop temperature update timer
                        _tempUpdateTimer?.Dispose();
                        _tempUpdateTimer = null;
                        tbCpuTemp.Text = "--";
                        tbGpuTemp.Text = "--";

                        // Reset device image to default (Mk1)
                        UpdateDeviceImage();

                        // Reset page title
                        tbPageTitle.Text = LocalizationService.Get("Hydro UI");

                        // Hide bottom bar on disconnect
                        bottomBar.Visibility = Visibility.Collapsed;
                        break;

                    case HydroUIService.WatercoolerConnectionState.Scanning:
                        break;
                }
            });
        }

        private void OnStatusChanged(object? sender, string status)
        {
            // Status messages are transient (e.g. "Sending pump command..."),
            // so we don't overwrite the connection state display.
        }

        /// <summary>
        /// Settings changed elsewhere (a preset, the tray menu) replace what the page shows, an
        /// unapplied edit included. This page's own saves come through here too, and change nothing.
        /// </summary>
        private void OnWaterCoolerSettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                // Adaptive Mode shows its own values; the draft is loaded when it lets go.
                if (_hydroUIService == null || _deviceApplier?.IsWatercoolerOverridden == true) return;

                if (!_hydroUIService.GetSettings().HasSamePageSettings(_applied))
                    LoadDraft();
            });
        }

        /// <summary>
        /// Updates the device image based on the connected device's model.
        /// Shows Mk2 image for LCT22002, Mk1 for everything else.
        /// </summary>
        private void UpdateDeviceImage()
        {
            string imageFile = "mk2.png"; // Default fallback

            if (_hydroUIService?.ConnectedDeviceName != null)
            {
                string name = _hydroUIService.ConnectedDeviceName;
                if (name.Contains("LCT22001", StringComparison.OrdinalIgnoreCase) || name.Contains("LCT22002", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Mk2", StringComparison.OrdinalIgnoreCase))
                {
                    imageFile = "mk2.png";
                } else if (name.Contains("LCT21001", StringComparison.OrdinalIgnoreCase) || name.Contains("LCT21002", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Mk1", StringComparison.OrdinalIgnoreCase) )
                {
                    imageFile = "mk1.png";
                }
            }

            // Decoded off the UI thread - see SafeImageSource (a synchronous
            // BitmapImage decode can be held by an AV file guard).
            string imageUri = $"pack://application:,,,/Assets/HydroUI/{imageFile}";
            _ = Task.Run(async () =>
            {
                var image = await Services.SafeImageSource.DecodeAsync(imageUri);
                if (image is null)
                    return;
                await Dispatcher.InvokeAsync(() => imgDevice.Source = image);
            });
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            // NOTE: Do NOT unsubscribe from service events here. WPF-UI caches scoped page
            // instances — the constructor (and InitializePage) runs only once. Unsubscribing
            // on Unloaded would break all live event delivery after the first navigation away
            // and back, because the page is reused instead of recreated.
            // The page is GC'd when the app exits and the DI container disposes.

            // Stop glow pulse timer to prevent leaks
            StopGlowPulse();

            // Stop temperature update timer
            _tempUpdateTimer?.Dispose();
            _tempUpdateTimer = null;

            // Reset snackbar state so it can show again on next page visit
            _adaptiveSnackbar = null;

            // An edit that was never applied does not wait for the next visit.
            LoadDraft();
        }

        #endregion

        /* ------------------------------------------------------------------ */
        /*  Adaptive Mode Override (Event-Driven)                              */
        /* ------------------------------------------------------------------ */

        /// <summary>
        /// Event handler for <see cref="DeviceApplier.WatercoolerOverrideChanged"/>.
        /// </summary>
        private void OnWatercoolerOverrideChanged(object? sender, bool isOverridden)
        {
            ApplyOverrideState(isOverridden);
        }

        /// <summary>
        /// Applies the override state: shows/hides snackbar, enables/disables controls,
        /// and syncs UI when override is lifted.
        /// </summary>
        private void ApplyOverrideState(bool isOverridden)
        {
            overlayAdaptiveWarning.Visibility = isOverridden ? Visibility.Visible : Visibility.Collapsed;

            if (isOverridden)
            {
                SetControlsEnabled(false);
                ShowAdaptiveSnackbar();
            }
            else
            {
                // Override lifted — hide snackbar and overlay regardless of connection state.
                HideAdaptiveSnackbar();

                // DeviceApplier already restored the settings and re-applied them to the device.
                LoadDraft();
                if (_hydroUIService?.IsConnected == true)
                    SetControlsEnabled(true);
            }
        }

        /// <summary>Writes the saved manual settings to a cooler that just connected.</summary>
        private async Task ReapplyUserSettingsAsync()
        {
            if (_hydroUIService == null) return;

            WaterCoolerSettings settings = _hydroUIService.GetSettings();
            try
            {
                if (settings.GetPumpVoltage() is var pump and not PumpVoltage.Off)
                    await _hydroUIService.WritePumpModeAsync(pump);
                if (settings.GetFanSpeed() is var fan and not FanSpeed.Off)
                    await _hydroUIService.WriteFanModeAsync(fan);

                if (settings.RgbEnabled)
                    await _hydroUIService.WriteRgbModeAsync(settings.GetRgbMode(), settings.GetRgbColor());
                else
                    await _hydroUIService.WriteRgbModeAsync(RgbState.Off, RgbColor.Red);
            }
            catch { /* non-critical during connect */ }
        }

        private void ShowAdaptiveSnackbar()
        {
            // Hide existing snackbar before showing a new one
            if (_adaptiveSnackbar != null)
                SnackbarPresenter.HideCurrent();

            _adaptiveSnackbar = new Wpf.Ui.Controls.Snackbar(SnackbarPresenter)
            {
                Title = "Adaptive Mode Override",
                Content = "Adaptive Mode is currently controlling the watercooler. Controls on this page are disabled.",
                Appearance = Wpf.Ui.Controls.ControlAppearance.Info,
                Icon = new Wpf.Ui.Controls.FontIcon { FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons"), Glyph = "\uF167", FontSize = 16, Margin = new System.Windows.Thickness(0, 0, 10, 0) },
                IsCloseButtonEnabled = false,
                Timeout = TimeSpan.FromHours(1), // effectively infinite — dismissed on page Unloaded
            };

            // Defer showing until the presenter is in the visual tree.
            // The page may be eagerly instantiated before navigation, in which case
            // the SnackbarPresenter isn't loaded yet and Show() would silently fail.
            if (SnackbarPresenter.IsLoaded)
                _adaptiveSnackbar.Show(true);
            else
                SnackbarPresenter.Loaded += (s, e) => _adaptiveSnackbar?.Show(true);
        }

        private void HideAdaptiveSnackbar()
        {
            SnackbarPresenter.HideCurrent();
            _adaptiveSnackbar = null;
        }

        /// <summary>
        /// Event handler for <see cref="DeviceApplier.WatercoolerPresetApplied"/>.
        /// Syncs the HydroUI page's UI controls to reflect the profile's values.
        /// </summary>
        private void OnWatercoolerPresetApplied(object? sender, WatercoolerPresetAppliedEventArgs e) => SyncUiFromPreset(e);

        /// <summary>
        /// Shows Adaptive Mode's values in place of the user's (event handler and Page_Loaded).
        /// </summary>
        private void SyncUiFromPreset(WatercoolerPresetAppliedEventArgs e)
        {
            _showing = true;
            try
            {
                cbxPumpVoltage.SelectedIndex = GetPumpVoltageIndex(e.PumpVoltage);
                cbxFanSpeed.SelectedIndex = GetFanSpeedIndex(e.FanSpeed);
                ShowRgb(true, e.RgbMode, e.RgbColor);
            }
            finally
            {
                _showing = false;
            }
        }

        /* ------------------------------------------------------------------ */
        /*  Flow Status                                                        */
        /* ------------------------------------------------------------------ */

        private FlowStatus _latestFlowStatus;
        private bool _flowStatusUpdatePending;

        private void OnFlowStatusChanged(object? sender, FlowStatus status)
        {
            // Coalesce rapid status changes: stash the latest value and queue at most
            // one Dispatcher action. If an update is already pending, the incoming event
            // only overwrites the cached value — the pending action will read it when it runs.
            // This prevents icon/text desync when e.g. Off → Starting → Ok fires rapidly.
            _latestFlowStatus = status;

            if (_flowStatusUpdatePending) return;
            _flowStatusUpdatePending = true;

            Application.Current.Dispatcher.InvokeAsync(
                (Action)(() =>
                {
                    UpdateFlowStatusUi(_latestFlowStatus);
                    _flowStatusUpdatePending = false;
                }),
                DispatcherPriority.Normal);
        }

        private void UpdateFlowStatusUi(FlowStatus status)
        {
            MahApps.Metro.IconPacks.PackIconLucideKind kind;
            string text;
            Brush foreground;

            (kind, text, foreground) = status switch
            {
                FlowStatus.Ok => (MahApps.Metro.IconPacks.PackIconLucideKind.CircleCheck, "Flow: OK",
                    new SolidColorBrush(Color.FromRgb(0, 0x9A, 0x00))),
                FlowStatus.Fault => (MahApps.Metro.IconPacks.PackIconLucideKind.CircleAlert, "Flow: Fault",
                    new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x00))),
                FlowStatus.Starting => (MahApps.Metro.IconPacks.PackIconLucideKind.Loader, "Flow: Starting...",
                    new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00))),
                FlowStatus.Off => (MahApps.Metro.IconPacks.PackIconLucideKind.DropletOff, "Flow: Off",
                    new SolidColorBrush((Color)(Application.Current.FindResource("TextFillColorSecondaryBrush") is SolidColorBrush b ? b.Color : Colors.Gray))),
                _ => (MahApps.Metro.IconPacks.PackIconLucideKind.Waves, "Flow: Unknown",
                    new SolidColorBrush((Color)(Application.Current.FindResource("TextFillColorSecondaryBrush") is SolidColorBrush b ? b.Color : Colors.Gray)))
            };

            FlowStatusIcon.Kind = kind;
            FlowStatusText.Text = text;
            FlowStatusIcon.Foreground = foreground;
        }

        /* ------------------------------------------------------------------ */
        /*  Firmware Version                                                   */
        /* ------------------------------------------------------------------ */

        private void OnFirmwareVersionReceived(object? sender, string version)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                // Extract version number from "MCU F/W Version: 2.0.0.4" or "CoolingSystem FW V2.0.0.4"
                string display = version;
                var colonIdx = version.LastIndexOf(':');
                if (colonIdx >= 0 && colonIdx < version.Length - 1)
                    display = version[(colonIdx + 1)..].Trim();
                else if (version.IndexOf('V', StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var vIdx = version.LastIndexOf('V');
                    if (vIdx >= 0 && vIdx < version.Length - 1)
                        display = "V" + version[(vIdx + 1)..].Trim();
                }

                FirmwareText.Text = "FW " + display;
                FirmwareBadge.Visibility = Visibility.Visible;
            });
        }

        /* ------------------------------------------------------------------ */
        /*  Standby / Resume                                                   */
        /* ------------------------------------------------------------------ */

        private async void btnStandby_Click(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService == null || !_hydroUIService.IsConnected) return;

            if (_hydroUIService.IsStandby)
            {
                // Resume
                await _hydroUIService.ExitStandbyAsync();
                UpdateStandbyButton(false);
            }
            else
            {
                // Enter standby
                await _hydroUIService.EnterStandbyAsync();
                UpdateStandbyButton(true);
            }
        }

        private void UpdateStandbyButton(bool isStandby)
        {
            if (isStandby)
            {
                StandbyIcon.Glyph = "\uE768"; // Sun/Resume
                StandbyText.Text = LocalizationService.Get("Resume");
                btnStandby.ToolTip = "Resume all outputs.";
            }
            else
            {
                StandbyIcon.Glyph = "\uE769"; // Power
                StandbyText.Text = LocalizationService.Get("Standby");
                btnStandby.ToolTip = "Pause all outputs while keeping BLE connected.";
            }
        }

        /* ------------------------------------------------------------------ */
        /*  Water Filling Cycle                                                */
        /* ------------------------------------------------------------------ */

        private void btnWaterFill_Click(object sender, RoutedEventArgs e)
        {
            if (_hydroUIService == null || !_hydroUIService.IsConnected) return;

            var dialog = new Views.Windows.WaterFillDialog(_hydroUIService);
            dialog.ShowDialog();
        }

        /* ------------------------------------------------------------------ */
        /*  Device Glow                                                        */
        /* ------------------------------------------------------------------ */

        /// <summary>Starts the subtle breathing glow animation when a device connects.</summary>
        private void StartGlowPulse()
        {
            _glowPulseTimer?.Dispose();
            _glowActive = true;
            _glowPulseDirection = true;
            rectGlowOverlay.Opacity = 0.2;
            _glowPulseTimer = new System.Threading.Timer(_ =>
            {
                if (!_glowActive)
                    return;

                // InvokeAsync with a pending guard, never a synchronous Invoke. Invoke blocks
                // this pool thread until the UI thread services it, and at 12.5 Hz (80 ms)
                // that piles up both queued callbacks and pool threads whenever the UI thread
                // is busy - measured on a live install: 4,388 threads, 2.4 GB working set and
                // 7.5 GB commit, of which ~1,435 were this timer.
                if (Interlocked.Exchange(ref _glowTickPending, 1) == 1)
                    return; // the UI has not caught up with the previous tick

                Dispatcher.InvokeAsync(() =>
                {
                    Volatile.Write(ref _glowTickPending, 0);
                    if (!_glowActive)
                        return;

                    var current = rectGlowOverlay.Opacity;
                    if (_glowPulseDirection)
                    {
                        if (current < 0.5)
                            rectGlowOverlay.Opacity = current + 0.008;
                        else
                            _glowPulseDirection = false;
                    }
                    else
                    {
                        if (current > 0.2)
                            rectGlowOverlay.Opacity = current - 0.008;
                        else
                            _glowPulseDirection = true;
                    }
                });
            }, null, 80, 80);
        }

        /// <summary>Stops the glow pulse and hides the glow when disconnected.</summary>
        private void StopGlowPulse()
        {
            _glowActive = false;
            var timer = _glowPulseTimer;
            _glowPulseTimer = null;
            timer?.Dispose();
            try
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    rectGlowOverlay.Opacity = 0;
                });
            }
            catch
            {
                // Dispatcher shut down — ignore
            }
        }

        /// <summary>Applies the Windows accent color as a decorative glow behind the cooler image.</summary>
        private void ApplyAccentGlow()
        {
            try
            {
                var accentColor = GetWindowsAccentColor();
                rectGlowOverlay.Fill = new SolidColorBrush(accentColor);
            }
            catch { /* element detached or color unavailable */ }
        }

        /// <summary>Reads the Windows 10/11 accent color from the registry.</summary>
        private static Color GetWindowsAccentColor()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
                if (key?.GetValue("AccentColor") is long accentLong)
                {
                    // Registry stores as 0x00BBGGRR (little-endian BGR)
                    var b = (byte)((accentLong >> 16) & 0xFF);
                    var g = (byte)((accentLong >> 8) & 0xFF);
                    var r = (byte)(accentLong & 0xFF);
                    return Color.FromRgb(r, g, b);
                }
            }
            catch { /* fall through to default */ }

            // Fallback: WPF-UI default blue
            return Color.FromRgb(0, 0x7A, 0xCC);
        }
    }
}
