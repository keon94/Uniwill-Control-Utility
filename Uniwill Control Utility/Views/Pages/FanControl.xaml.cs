using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.Misc;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;
using UCU.Contracts.Capabilities;

namespace Uniwill_Control_Utility.Views.Pages
{
    public partial class FanControl : Page
    {
 
        private readonly IHardwareMonitoringService _hardwareMonitoring;
        private readonly EcTelemetryService _ecTelemetry;
        private readonly IFanCapability? _fan;
        private readonly IEngineCapability? _engine;
        private readonly FlydigiCoolerHidService _flydigiService;
        private readonly FlydigiCoolerBleService _bs1Service;
        private readonly DeviceApplier _deviceApplier;
        private bool _loadingSettings;
        private DispatcherTimer? _statusTimer;
        private IDisposable? _monitoringLease;
        private Wpf.Ui.Controls.Snackbar? _adaptiveSnackbar;
        private Wpf.Ui.Controls.Snackbar? _stockPresetSnackbar;

        // Smart Fan Mode (cross-sensor polling loop)
        private EcSmartFanControl? _smartFanControl;
        private FlydigiTemperatureProvider? _smartFanTempProvider;

        // Concurrency: serialize all EC access to prevent AccessViolationException
        // from concurrent native I/O on the same handle.
        private readonly SemaphoreSlim _ecSemaphore = new(1, 1);
        private CancellationTokenSource _pageCts = new();
        private bool _isUnloaded;

        // Tracks whether Smart Fan Mode was active before Turbo was enabled,
        // so we can restore it when Turbo is disabled.
        private bool _smartFanWasActiveBeforeTurbo;

        // The fan profile the page shows and edits: Air or Water. Only the one for the
        // cooling attached now is live; edits to the other are saved and reach the fans
        // when its cooling does (a cooler change re-applies the preset, and with it the
        // fan profile).
        private CoolingVariant _shown;
        private bool ShownIsLive => _shown == PresetProfiles.CurrentVariant;
        private FanControlSettings LoadShown() => FanControlSettingsService.Load(_shown);

        private readonly CurveSlot _unifiedSlot;
        private readonly CurveSlot _cpuSlot;
        private readonly CurveSlot _gpuSlot;

        /// <summary>The curves in use: the unified one, or the CPU and GPU pair.</summary>
        private CurveSlot[] ActiveSlots =>
            tsUnifiedCurve.IsChecked == true ? new[] { _unifiedSlot } : new[] { _cpuSlot, _gpuSlot };

        public FanControl(
            IHardwareMonitoringService hardwareMonitoring,
            DeviceApplier deviceApplier,
            EcTelemetryService ecTelemetry,
            IFanCapability? fanCapability = null,
            IEngineCapability? engineCapability = null,
            FlydigiCoolerHidService? flydigiService = null,
            FlydigiCoolerBleService? bs1Service = null)
        {
            _hardwareMonitoring = hardwareMonitoring;
            _deviceApplier = deviceApplier;
            _ecTelemetry = ecTelemetry;
            _fan = fanCapability;
            _engine = engineCapability;
            _flydigiService = flydigiService;
            _bs1Service = bs1Service;
            InitializeComponent();

            _unifiedSlot = new CurveSlot(UnifiedPicker, FanCurveEditor, s => s.UnifiedPreset, (s, name) => s.UnifiedPreset = name);
            _cpuSlot = new CurveSlot(CpuPicker, CpuFanCurveEditor, s => s.CpuPreset, (s, name) => s.CpuPreset = name);
            _gpuSlot = new CurveSlot(GpuPicker, GpuFanCurveEditor, s => s.GpuPreset, (s, name) => s.GpuPreset = name);

            // Subscribe to DeviceApplier override events
            _deviceApplier.EcFanOverrideChanged += OnEcFanOverrideChanged;
            _deviceApplier.EcFanPresetApplied += OnEcFanPresetApplied;
            _deviceApplier.ManualControlLockChanged += OnManualControlLockChanged;

            // Subscribe to settings changes from external callers (e.g., tray menu)
            // so the page UI stays in sync when the user changes settings from niTray.
            FanControlSettingsService.SettingsChanged += OnFanSettingsChanged;

            foreach (CurveSlot slot in new[] { _unifiedSlot, _cpuSlot, _gpuSlot })
            {
                slot.Editor.CurveChanged += (_, _) => OnCurveEdited(slot);
                slot.Picker.ProfileSelected += (_, name) => SelectProfile(slot, name);
                slot.Picker.ProfileAdded += (_, name) => AddProfile(slot, name);
                slot.Picker.ProfileRenamed += (_, rename) => RenameProfile(rename);
                slot.Picker.ProfileDeleted += (_, name) => DeleteProfile(name);
            }

            // Update banner when Flydigi connection state changes (affects cooler name)
            _flydigiService.ConnectionStateChanged += (s, e) => UpdateBanner();
            _bs1Service.ConnectionStateChanged += (s, e) => UpdateBanner();

            // The timer is created here because Page_Loaded only starts it; the hardware
            // probe is NOT done here - a constructor runs on the UI thread and the probe
            // can wait for a starting service. Page_Loaded probes asynchronously.
            _statusTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _statusTimer.Tick += StatusTimer_Tick;
        }

        private void SetStatusText(string message)
        {
            StatusText.Text = message;
        }

        #region Adaptive Mode Override

        private void OnEcFanOverrideChanged(object? sender, bool isOverridden)
        {
            ApplyOverrideState(isOverridden);

            // Adaptive Mode's curve was only shown here: bring back the user's own profile.
            if (!isOverridden && !_isUnloaded)
            {
                LoadShownProfile(LoadShown());
                UpdateBanner();
            }

            // Adaptive Mode owns the overlay while it is active. When it lifts, the EC
            // manual-control gate may still be locked by a stock preset, which needs the
            // same overlay back with its own snackbar.
            if (!isOverridden && _deviceApplier.IsManualControlLocked)
                ApplyStockPresetState(true);
        }

        private void OnManualControlLockChanged(object? sender, bool isLocked)
        {
            ApplyStockPresetState(isLocked);
        }

        /// <summary>
        /// Called when Fan Control settings change from external sources (e.g., tray menu).
        /// Syncs the page UI to match the new persisted state without re-applying the
        /// curve to the EC (the external caller already did that).
        /// </summary>
        private void OnFanSettingsChanged(object? sender, EventArgs e)
        {
            // Skip if the page is not currently visible — Page_Loaded will reload.
            if (_isUnloaded) return;

            // Skip if we're currently loading settings (avoid feedback loop from
            // our own saves, which also fire this event).
            if (_loadingSettings) return;

            Dispatcher.Invoke(() =>
            {
                try
                {
                    var settings = LoadShown();

                    // Sync unified/split mode if it changed (e.g., from a custom preset apply)
                    bool unifiedWasChecked = tsUnifiedCurve.IsChecked == true;
                    if (unifiedWasChecked != settings.UnifiedMode)
                    {
                        // Full reload needed — apply all settings including curve editors
                        _loadingSettings = true;
                        ApplySettings(settings);
                        InitializeTempThresholdInputs();
                        _loadingSettings = false;
                        UpdateBanner();
                        return;
                    }

                    // Sync Smart Fan Mode toggle
                    _loadingSettings = true;
                    bool smartFanWasChecked = tsSmartFanMode.IsChecked == true;
                    tsSmartFanMode.IsChecked = settings.EcSmartFanMode;

                    // If Smart Fan Mode was toggled from the tray, update the control loop.
                    if (smartFanWasChecked != settings.EcSmartFanMode && _fan is not null)
                    {
                        if (settings.EcSmartFanMode)
                        {
                            // Enable Smart Fan Mode
                            if (_smartFanTempProvider == null)
                                _smartFanTempProvider = new FlydigiTemperatureProvider();

                            _smartFanControl = EcSmartFanControl.GetOrCreate(
                                _fan,
                                _smartFanTempProvider,
                                settings,
                                GetActiveCurve(),
                                GetActiveTemperatures());

                            if (!_smartFanControl.HasTemperatureSubscribers)
                            {
                                _smartFanControl.TemperatureUpdated += (s, ev) => { };
                            }

                            _smartFanControl.UpdateCurve(GetActiveCurve(), GetActiveTemperatures());
                            _smartFanControl.UpdateSettings(settings);
                            _smartFanControl.Start();
                            SmartFanCard.IsExpanded = true;
                        }
                        else
                        {
                            // Disable Smart Fan Mode
                            EcSmartFanControl.ClearInstance();
                            _smartFanControl = null;
                            SmartFanCard.IsExpanded = false;
                            // No need to apply the curve here — the tray handler already
                            // applied the normal fan curve when it stopped Smart Fan.
                        }
                    }

                    // Sync preset combo boxes if they changed (e.g., from a custom preset apply)
                    if (ActiveSlots.Any(slot => slot.Shown != slot.SelectionIn(settings)))
                    {
                        // Reload curve editors with the new preset selections
                        ApplySettings(settings);
                        InitializeTempThresholdInputs();
                        UpdateBanner();
                    }

                    // Sync temp source dropdown
                    int tempSourceIndex = settings.EcSmartFanTempSource.ToLowerInvariant() switch
                    {
                        "cpu" => 1,
                        "gpu" => 2,
                        _ => 0
                    };
                    if (cbxSmartFanTempSource.SelectedIndex != tempSourceIndex)
                    {
                        cbxSmartFanTempSource.SelectedIndex = tempSourceIndex;
                    }

                    _loadingSettings = false;
                }
                catch { /* Non-critical: tray sync failure shouldn't crash the page */ }
            });
        }

        private void OnEcFanPresetApplied(object? sender, EcFanPresetAppliedEventArgs e)
        {
            // Only update UI if the page is currently loaded and visible.
            // If the page is unloaded (user navigated away), skip — the next
            // navigation will load settings from disk via ApplySettings.
            if (_isUnloaded) return;

            // What was applied is on the fans now; show it over the live fan profile.
            ShowCooling(PresetProfiles.CurrentVariant);

            // Update UI controls to reflect the preset being applied.
            // Use _loadingSettings to prevent SelectionChanged handlers from
            // firing and corrupting state during the bulk update.
            _loadingSettings = true;
            try
            {
                if (e.UnifiedMode)
                {
                    tsUnifiedCurve.IsChecked = true;
                    UnifiedCard.IsExpanded = true;
                    SplitCurvePanel.Visibility = Visibility.Collapsed;

                    if (e.CpuTemps != null)
                        FanCurveEditor.Temperatures = e.CpuTemps;

                    _unifiedSlot.ShowOverride(CurveFor(e.PresetName, e.CustomDuties));
                }
                else
                {
                    tsUnifiedCurve.IsChecked = false;
                    UnifiedCard.IsExpanded = false;
                    SplitCurvePanel.Visibility = Visibility.Visible;

                    if (e.CpuTemps != null)
                        CpuFanCurveEditor.Temperatures = e.CpuTemps;
                    if (e.GpuTemps != null)
                        GpuFanCurveEditor.Temperatures = e.GpuTemps;

                    _cpuSlot.ShowOverride(CurveFor(e.PresetName, e.CpuPresetDuties));
                    _gpuSlot.ShowOverride(CurveFor(e.PresetName, e.GpuPresetDuties));
                }

                SetCurveEdited(false);
                UpdateBanner();
                // Update smart fan control with the new curve
                UpdateSmartFanCurve();
            }
            finally
            {
                _loadingSettings = false;
            }
        }

        private static EcFanCurve CurveFor(string presetName, int[]? duties) =>
            duties?.Length == EcFanCurve.ZoneCount
                ? EcFanCurve.FromDuties(presetName, duties)
                : EcFanCurve.CreateDefault(presetName);

        private void ApplyOverrideState(bool isOverridden)
        {
            if (isOverridden)
            {
                overlayAdaptiveWarning.Visibility = Visibility.Visible;
                SetControlsEnabled(false);
                ShowAdaptiveSnackbar();
            }
            else
            {
                overlayAdaptiveWarning.Visibility = Visibility.Collapsed;
                SetControlsEnabled(true);
                HideAdaptiveSnackbar();
            }
        }

        private void ShowAdaptiveSnackbar()
        {
            if (_adaptiveSnackbar != null)
                SnackbarPresenter.HideCurrent();

            _adaptiveSnackbar = new Wpf.Ui.Controls.Snackbar(SnackbarPresenter)
            {
                Title = "Adaptive Mode Override",
                Content = "Adaptive Mode is currently controlling the EC fan curves. Controls on this page are currently disabled.",
                Appearance = Wpf.Ui.Controls.ControlAppearance.Info,
                Icon = new Wpf.Ui.Controls.FontIcon { FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons"), Glyph = "\uF167", FontSize = 16, Margin = new System.Windows.Thickness(0, 0, 10, 0) },
                IsCloseButtonEnabled = false,
                Timeout = TimeSpan.FromHours(1),
            };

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
        /// Applies the "EC manual control unavailable" state. The firmware makes manual
        /// EC control and the OEM Performance-button engine mutually exclusive, so while
        /// a stock preset is active the fan curves it accepts are the firmware's own.
        /// Adaptive Mode override owns the same overlay and wins when both would apply.
        /// </summary>
        private void ApplyStockPresetState(bool isLocked)
        {
            if (_deviceApplier.IsEcFanOverridden)
                return;

            // The saved curve is only in effect while a Custom preset owns the fans.
            // Collapse the whole curve area and name the firmware preset instead, so
            // the page never shows a curve the hardware is not running.
            CurveArea.Visibility = isLocked ? Visibility.Collapsed : Visibility.Visible;
            StockPresetNotice.Visibility = isLocked ? Visibility.Visible : Visibility.Collapsed;

            if (isLocked)
            {
                string preset = PresetProfileApplier.DisplayName(PresetProfiles.RunningKey);
                txtStockPresetTitle.Text = LocalizationService.Format("{0} preset is driving the fans", preset);
                overlayAdaptiveWarning.Visibility = Visibility.Visible;
                SetControlsEnabled(false);
                ShowStockPresetSnackbar();
            }
            else
            {
                overlayAdaptiveWarning.Visibility = Visibility.Collapsed;
                SetControlsEnabled(true);
                HideStockPresetSnackbar();
            }
        }

        private void ShowStockPresetSnackbar()
        {
            if (_stockPresetSnackbar != null)
                SnackbarPresenter.HideCurrent();

            string preset = PresetProfileApplier.DisplayName(PresetProfiles.RunningKey);
            _stockPresetSnackbar = new Wpf.Ui.Controls.Snackbar(SnackbarPresenter)
            {
                Title = "Stock Preset Active",
                Content = $"{preset} preset applied — fan control customization is only possible with a Custom preset.",
                Appearance = Wpf.Ui.Controls.ControlAppearance.Info,
                Icon = new Wpf.Ui.Controls.FontIcon { FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons"), Glyph = "\uF167", FontSize = 16, Margin = new System.Windows.Thickness(0, 0, 10, 0) },
                IsCloseButtonEnabled = false,
                Timeout = TimeSpan.FromHours(1),
            };

            if (SnackbarPresenter.IsLoaded)
                _stockPresetSnackbar.Show(true);
            else
                SnackbarPresenter.Loaded += (s, e) => _stockPresetSnackbar?.Show(true);
        }

        private void HideStockPresetSnackbar()
        {
            SnackbarPresenter.HideCurrent();
            _stockPresetSnackbar = null;
        }

        private void SetControlsEnabled(bool enabled)
        {
            foreach (var child in UniwillAvailable.Children)
            {
                if (child is FrameworkElement fe)
                {
                    fe.IsEnabled = enabled;
                }
            }

            // Also disable/enable the bottom bar buttons
            ActionButtons.IsEnabled = enabled;
        }

        #endregion

        private async void ReadFanRpm()
        {
            try
            {
                if (_fan is null) return;

                int rpm = await _ecTelemetry.RefreshMainFanRpmAsync();
                if (!_isUnloaded && rpm > 0)
                    SetStatusText($"{rpm} RPM");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to read fan RPM: {ex.Message}");
            }
        }

        private void StatusTimer_Tick(object? sender, EventArgs e)
        {
            // Skip polling when the app is minimized — no point reading hardware
            // while the user isn't looking at the UI.
            if (Application.Current.MainWindow?.WindowState == WindowState.Minimized)
                return;

            try
            {
                // Get metrics from hardware monitoring (temp, usage, power, clock)
                var snapshot = _hardwareMonitoring.ReadSnapshot();

                // Enrich with the shared EC cache. Native EC reads run on a worker
                // and never block this DispatcherTimer callback.
                if (_fan is not null)
                {
                    EcFanDutySnapshot ecSnapshot = _ecTelemetry.ReadFanDuty();
                    snapshot = snapshot with
                    {
                        CpuFanSpeed = ecSnapshot.CpuFanPercent,
                        GpuFanSpeed = ecSnapshot.GpuFanPercent
                    };
                }

                // Update both controls from the single enriched snapshot
                CpuControl.UpdateMetrics(snapshot);
                GpuControl.UpdateMetrics(snapshot);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to read status: {ex.Message}");
            }
        }

      #region Info Banner

        private void UpdateBanner()
        {
            var bannerState = GetBannerState();

            string coolerName = GetCoolerName();

            Wpf.Ui.Controls.InfoBarSeverity newSeverity;
            string newMessage;

            switch (bannerState)
            {
                case BannerState.FanOff:
                    newSeverity = Wpf.Ui.Controls.InfoBarSeverity.Error;
                    newMessage =
                        $"An \"Off\" fan curve has been applied. Make sure that you are using a {coolerName} cooler to avoid long-term hardware damage.";
                    break;

                case BannerState.ZeroApplied:
                    newSeverity = Wpf.Ui.Controls.InfoBarSeverity.Error;
                    newMessage =
                        $"A zero-fan setting has been applied. Make sure that you are using a {coolerName} cooler to avoid long-term hardware damage.";
                    break;

                case BannerState.LowCurve:
                    newSeverity = Wpf.Ui.Controls.InfoBarSeverity.Warning;
                    newMessage =
                        $"A low fan curve has been applied. Make sure that you are using a {coolerName} cooler to avoid long-term hardware damage.";
                    break;

                default:
                    newSeverity = Wpf.Ui.Controls.InfoBarSeverity.Informational;
                    newMessage =
                        "Default profiles cannot be edited. Press + to add your own; right-click one of yours in the list to delete it.";
                    break;
            }

            // Only refresh if something actually changed — avoids unnecessary re-render.
            if (InfoBanner.Severity == newSeverity && InfoBanner.Message == newMessage)
                return;

            // WPF UI's InfoBar doesn't reliably re-render the Message content when
            // Severity and Message change on the same dispatcher tick. Close first,
            // then re-open on the next frame so the template picks up both properties.
            InfoBanner.IsOpen = false;
            InfoBanner.Severity = newSeverity;
            InfoBanner.Message = newMessage;

            Dispatcher.Invoke(() => InfoBanner.IsOpen = true,
                System.Windows.Threading.DispatcherPriority.Background);
        }

        private enum BannerState
        {
            Info,
            FanOff,
            ZeroApplied,
            LowCurve
        }

        private BannerState GetBannerState()
        {
            if (ActiveSlots.Any(slot => slot.Shown == "Off"))
                return BannerState.FanOff;

            // Zone 0 is always 0, so only zones 1-10 of the user's own curves are judged.
            int[] highestDuties = ActiveSlots
                .Where(slot => !EcFanCurve.IsDefault(slot.Shown))
                .Select(slot => slot.Curve.Duties.Skip(1).Max())
                .ToArray();

            if (highestDuties.Length == ActiveSlots.Length && highestDuties.All(duty => duty == 0))
                return BannerState.ZeroApplied;

            return highestDuties.Any(duty => duty <= 25) ? BannerState.LowCurve : BannerState.Info;
        }

        private string GetCoolerName()
        {
            if (_flydigiService?.IsConnected == true || _bs1Service?.IsConnected == true)
                return "Flydigi";
            return "positive pressure";
        }

        #endregion

        #region Settings Persistence

        private void ApplySettings(FanControlSettings settings)
        {
            // Apply temperature thresholds if user customized them
            if (settings.CpuTempThresholds != null && settings.CpuTempThresholds.Length == 11)
            {
                CpuFanCurveEditor.Temperatures = settings.CpuTempThresholds;
            }
            else
            {
                CpuFanCurveEditor.Temperatures = EcFanCurve.CpuTemperatures;
            }

            if (settings.GpuTempThresholds != null && settings.GpuTempThresholds.Length == 11)
            {
                GpuFanCurveEditor.Temperatures = settings.GpuTempThresholds;
            }
            else
            {
                GpuFanCurveEditor.Temperatures = EcFanCurve.GpuTemperatures;
            }

            if (settings.UnifiedTempThresholds != null && settings.UnifiedTempThresholds.Length == 11)
            {
                FanCurveEditor.Temperatures = settings.UnifiedTempThresholds;
            }
            else
            {
                FanCurveEditor.Temperatures = EcFanCurve.CpuTemperatures;
            }

            // Restore saved preset selections and Custom duties.
            if (settings.UnifiedMode)
            {
                tsUnifiedCurve.IsChecked = true;
                UnifiedCard.IsExpanded = true;
                SplitCurvePanel.Visibility = Visibility.Collapsed;
                UnifiedTempsCard.Visibility = Visibility.Visible;
                SmartFanCard.Visibility = Visibility.Visible;
                _unifiedSlot.Show(settings);
            }
            else
            {
                tsUnifiedCurve.IsChecked = false;
                UnifiedCard.IsExpanded = false;
                SplitCurvePanel.Visibility = Visibility.Visible;
                UnifiedTempsCard.Visibility = Visibility.Collapsed;
                SmartFanCard.Visibility = Visibility.Collapsed;
                _cpuSlot.Show(settings);
                _gpuSlot.Show(settings);
            }

            // Restore Smart Fan Mode UI state
            tsSmartFanMode.IsChecked = settings.EcSmartFanMode;
            SmartFanCard.IsExpanded = settings.EcSmartFanMode;
            int tempSourceIndex = settings.EcSmartFanTempSource.ToLowerInvariant() switch
            {
                "cpu" => 1,
                "gpu" => 2,
                _ => 0 // "max"
            };
            cbxSmartFanTempSource.SelectedIndex = tempSourceIndex;

            SetCurveEdited(false);
        }

        private void btnAirFans_Click(object sender, RoutedEventArgs e) => ShowCooling(CoolingVariant.Air);
        private void btnWaterFans_Click(object sender, RoutedEventArgs e) => ShowCooling(CoolingVariant.Water);

        /// <summary>Shows the other cooling's fan profile.</summary>
        private void ShowCooling(CoolingVariant cooling)
        {
            if (cooling == _shown) return;

            _shown = cooling;
            LoadShownProfile(LoadShown());
        }

        private void LoadShownProfile(FanControlSettings settings)
        {
            _loadingSettings = true;
            ApplySettings(settings);
            InitializeTempThresholdInputs();
            _loadingSettings = false;

            Style? normal = FindResource("ProfileButtonStyle") as Style;
            Style? active = FindResource("ProfileButtonActiveStyle") as Style;
            btnAirFans.Style = _shown == CoolingVariant.Air ? active : normal;
            btnWaterFans.Style = _shown == CoolingVariant.Water ? active : normal;

            UpdateBanner();
        }

        private void InitializeTempThresholdInputs()
        {
            PopulateTempGrid(ugUnifiedTemps, ugUnifiedTempInputs, FanCurveEditor.Temperatures, "Unified");
            PopulateTempGrid(ugCpuTemps, ugCpuTempInputs, CpuFanCurveEditor.Temperatures, "CPU");
            PopulateTempGrid(ugGpuTemps, ugGpuTempInputs, GpuFanCurveEditor.Temperatures, "GPU");
        }

        private void PopulateTempGrid(UniformGrid labelsGrid, UniformGrid inputsGrid, int[] temps, string prefix)
        {
            labelsGrid.Children.Clear();
            inputsGrid.Children.Clear();

            for (int i = 0; i < temps.Length; i++)
            {
                // Zone label
                var label = new TextBlock
                {
                    Text = i == 0 ? "OFF" : $"Z{i}",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 10,
                    Foreground = (Brush?)Application.Current.Resources["TextFillColorTertiaryBrush"],
                };
                labelsGrid.Children.Add(label);

                // Temperature input
                var textBox = new TextBox
                {
                    Text = temps[i].ToString(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Width = 40,
                    Padding = new Thickness(2, 2, 2, 2),
                    FontSize = 11,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    Tag = new object[] { prefix, i },
                };
                WatchTempInput(textBox);
                inputsGrid.Children.Add(textBox);
            }
        }

        /// <summary>Typing already enables Apply; clicking it moves the focus, which hands the value over.</summary>
        private void WatchTempInput(TextBox textBox)
        {
            textBox.TextChanged += (_, _) => SetCurveEdited(true);
            textBox.LostKeyboardFocus += TempTextBox_LostFocus;
        }

        private void TempTextBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            // A box replaced by a reload must not write its old value into the new curve.
            if (sender is not TextBox { Parent: not null } tb) return;
            if (tb.Tag is not object[] tag || tag.Length != 2) return;

            string prefix = (string)tag[0];
            int index = (int)tag[1];

            if (!int.TryParse(tb.Text, out int value))
            {
                // Revert to original value on invalid input
                tb.Text = "0";
                value = 0;
            }

            value = Math.Clamp(value, 0, 127);
            tb.Text = value.ToString();

            // Update the corresponding editor's temperatures array
            int[]? newTemps = null;
            if (prefix == "Unified")
                newTemps = (int[])FanCurveEditor.Temperatures.Clone();
            else if (prefix == "CPU")
                newTemps = (int[])CpuFanCurveEditor.Temperatures.Clone();
            else if (prefix == "GPU")
                newTemps = (int[])GpuFanCurveEditor.Temperatures.Clone();

            if (newTemps != null && index < newTemps.Length)
            {
                newTemps[index] = value;
                if (prefix == "Unified")
                    FanCurveEditor.Temperatures = newTemps;
                else if (prefix == "CPU")
                    CpuFanCurveEditor.Temperatures = newTemps;
                else
                    GpuFanCurveEditor.Temperatures = newTemps;
            }
        }

        /// <summary>Reset unified temperature thresholds to XMG Control Center defaults.</summary>
        private void btnResetUnifiedTemps_Click(object sender, RoutedEventArgs e)
        {
            ResetTempsToDefault(FanCurveEditor, ugUnifiedTemps, ugUnifiedTempInputs);
        }

        /// <summary>Reset CPU temperature thresholds to XMG Control Center defaults.</summary>
        private void btnResetCpuTemps_Click(object sender, RoutedEventArgs e)
        {
            ResetTempsToDefault(CpuFanCurveEditor, ugCpuTemps, ugCpuTempInputs);
        }

        /// <summary>Reset GPU temperature thresholds to XMG Control Center defaults.</summary>
        private void btnResetGpuTemps_Click(object sender, RoutedEventArgs e)
        {
            ResetTempsToDefault(GpuFanCurveEditor, ugGpuTemps, ugGpuTempInputs);
        }

        private void ResetTempsToDefault(
            Uniwill_Control_Utility.Views.Controls.EcFanCurveEditor editor,
            UniformGrid labelsGrid, UniformGrid inputsGrid)
        {
            int[] defaults = EcFanCurve.DefaultTemperatures;
            editor.Temperatures = (int[])defaults.Clone();

            // Refresh the input boxes
            inputsGrid.Children.Clear();
            foreach (var temp in defaults)
            {
                var textBox = new TextBox
                {
                    Text = temp.ToString(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Width = 40,
                    Padding = new Thickness(2, 2, 2, 2),
                    FontSize = 11,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                };
                // Re-derive prefix from which grid we're updating
                string prefix = labelsGrid == ugUnifiedTemps ? "Unified"
                              : labelsGrid == ugCpuTemps ? "CPU"
                              : "GPU";
                int index = inputsGrid.Children.Count;
                textBox.Tag = new object[] { prefix, index };
                WatchTempInput(textBox);
                inputsGrid.Children.Add(textBox);
            }

            SetCurveEdited(true);
        }

        #endregion

        #region Curve Profiles

        /// <summary>One curve of the page: its picker, its editor and the setting that names it.</summary>
        private sealed class CurveSlot
        {
            private readonly Func<FanControlSettings, string> _selection;
            private readonly Action<FanControlSettings, string> _select;

            public CurveProfilePicker Picker { get; }
            public EcFanCurveEditor Editor { get; }

            /// <summary>
            /// The profile the editor holds; null before the first load and while Adaptive Mode
            /// shows a curve that is no profile of this page.
            /// </summary>
            public string? Shown { get; private set; }

            /// <summary>
            /// The curve in use. The editor may hold a changed one; only Apply takes it over,
            /// so nothing but the editor itself reads an unapplied edit.
            /// </summary>
            public EcFanCurve Curve { get; private set; }

            /// <summary>The temperature thresholds in use, like <see cref="Curve"/>.</summary>
            public int[] Temperatures { get; private set; }

            public CurveSlot(CurveProfilePicker picker, EcFanCurveEditor editor,
                Func<FanControlSettings, string> selection, Action<FanControlSettings, string> select)
            {
                Picker = picker;
                Editor = editor;
                _selection = selection;
                _select = select;
                TakeOverEditor();
            }

            public string SelectionIn(FanControlSettings settings) => _selection(settings);

            public void SelectIn(FanControlSettings settings, string name) => _select(settings, name);

            public void Show(FanControlSettings settings)
            {
                ShowNames(settings);
                Editor.SetCurve(settings.CurveOf(Shown));
                Editor.IsReadOnly = EcFanCurve.IsDefault(Shown);
                TakeOverEditor();
            }

            /// <summary>Only the picker: after a rename the editor keeps what it holds.</summary>
            public void ShowNames(FanControlSettings settings)
            {
                Shown = SelectionIn(settings);
                Picker.Show(EcFanCurve.DefaultNames, settings.CustomCurves.Select(c => c.Name), Shown);
            }

            public void ShowOverride(EcFanCurve curve)
            {
                Shown = null;
                Picker.Show(EcFanCurve.DefaultNames, Enumerable.Empty<string>(), curve.Name);
                Editor.SetCurve(curve);
                Editor.IsReadOnly = true;
                TakeOverEditor();
            }

            [MemberNotNull(nameof(Curve), nameof(Temperatures))]
            public void TakeOverEditor()
            {
                Curve = Editor.GetCurve();
                Curve.Name = Shown ?? string.Empty;
                Temperatures = Editor.Temperatures;
            }
        }

        private void OnCurveEdited(CurveSlot slot)
        {
            // CPU and GPU may share one custom profile: both editors show the edit.
            foreach (CurveSlot other in ActiveSlots.Where(s => s != slot && s.Shown == slot.Shown))
                other.Editor.SetCurve(slot.Editor.GetCurve());

            SetCurveEdited(true);
            SetStatusText(LocalizationService.Get("Ready")); // no longer "applied"
        }

        /// <summary>An edited curve is neither saved nor run until the user presses Apply.</summary>
        private void SetCurveEdited(bool edited) => btnApplyCurve.IsEnabled = edited;

        private void btnApplyCurve_Click(object sender, RoutedEventArgs e)
        {
            FanControlSettings settings = LoadShown();
            foreach (CurveSlot slot in ActiveSlots)
            {
                slot.TakeOverEditor();
                if (slot.Shown is not null)
                    settings.StoreCustomDuties(slot.Shown, slot.Curve.Duties);
            }
            settings.CpuTempThresholds = CpuFanCurveEditor.Temperatures;
            settings.GpuTempThresholds = GpuFanCurveEditor.Temperatures;
            settings.UnifiedTempThresholds = FanCurveEditor.Temperatures;
            FanControlSettingsService.Save(settings);

            SetCurveEdited(false);
            UpdateBanner();
            UpdateSmartFanCurve();
            ApplyCurveInBackground();
        }

        private void SelectProfile(CurveSlot slot, string name) =>
            ChangeProfiles(settings => slot.SelectIn(settings, name));

        /// <summary>A new profile starts as a copy of the curve shown, and is selected.</summary>
        private void AddProfile(CurveSlot slot, string name) =>
            ChangeProfiles(settings =>
            {
                settings.CustomCurves.Add(new CustomFanCurve(name, slot.Editor.GetCurve().Duties));
                slot.SelectIn(settings, name);
            });

        /// <summary>The curve only changes its name, so nothing is applied and an edit stays in the editor.</summary>
        private void RenameProfile(CurveProfileRename rename)
        {
            FanControlSettings settings = LoadShown();
            settings.RenameCustomCurve(rename.From, rename.To);
            foreach (CurveSlot slot in ActiveSlots)
                slot.ShowNames(settings);
            FanControlSettingsService.Save(settings);
            PresetCurves.RenameFanCurve(_shown, rename.From, rename.To);
        }

        private void DeleteProfile(string name) =>
            ChangeProfiles(settings => settings.RemoveCustomCurve(name));

        /// <summary>Changes the shown cooling's profiles or selection, and runs the result.</summary>
        private void ChangeProfiles(Action<FanControlSettings> change)
        {
            FanControlSettings settings = LoadShown();
            change(settings);
            FanControlSettingsService.Save(settings);
            LoadShownProfile(settings);

            UpdateSmartFanCurve();
            ApplyCurveInBackground();
        }
        #endregion

        #region Unified Curve

        private void tsUnifiedCurve_Checked(object sender, RoutedEventArgs e) => SwitchCurveMode(unified: true);

        private void tsUnifiedCurve_Unchecked(object sender, RoutedEventArgs e) => SwitchCurveMode(unified: false);

        private void SwitchCurveMode(bool unified)
        {
            // Skip if triggered by ApplySettings
            if (_loadingSettings) return;

            FanControlSettings settings = LoadShown();
            settings.UnifiedMode = unified;

            // Smart Fan Mode requires unified mode.
            if (!unified)
            {
                settings.EcSmartFanMode = false;
                if (ShownIsLive)
                    _smartFanControl?.Stop();
            }

            _loadingSettings = true;
            try
            {
                ApplySettings(settings);
            }
            finally
            {
                _loadingSettings = false;
            }

            FanControlSettingsService.Save(settings);
            ApplyCurveInBackground();
            UpdateBanner();
        }

        /// <summary>A click on the card's header expands it: the toggle follows, and switches the mode.</summary>
        private void UnifiedCard_Expanded(object sender, RoutedEventArgs e) => tsUnifiedCurve.IsChecked = true;

        private void UnifiedCard_Collapsed(object sender, RoutedEventArgs e) => tsUnifiedCurve.IsChecked = false;

        #endregion

       #region Apply / Restore

        /// <summary>
        /// Applies the curves in use, already saved, to the EC in the background.
        /// Returns immediately — the UI never blocks.
        /// </summary>
        private void ApplyCurveInBackground()
        {
            if (_fan is null)
            {
                SetStatusText("EC not available");
                return;
            }

            // The other cooling's profile is only stored; it reaches the fans with its cooling.
            if (!ShownIsLive)
                return;

            // Skip static curve apply when Smart Fan Mode is active — the polling
            // loop manages the EC curve tables and would be overwritten.
            if (_smartFanControl?.IsActive == true)
            {
                SetStatusText(LocalizationService.Get("Fan curve applied"));
                return;
            }

            CurveSlot cpu = ActiveSlots[0];
            CurveSlot gpu = ActiveSlots[^1];
            var (cpuCurve, cpuTemps) = (cpu.Curve, cpu.Temperatures);
            var (gpuCurve, gpuTemps) = (gpu.Curve, gpu.Temperatures);
            SetStatusText("Applying fan curve...");

            _ = Task.Run(async () =>
            {
                try
                {
                    await _ecSemaphore.WaitAsync(_pageCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return; // Page unloaded, skip apply
                }
                try
                {
                    await _fan!.ApplyCurveAsync(cpuCurve.ToCurveDto(), gpuCurve.ToCurveDto(), cpuTemps, gpuTemps).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"ERROR | FanControl: ApplyCurveInBackground failed: {ex}");
                    Dispatcher.Invoke(() =>
                    {
                        if (!_isUnloaded)
                        {
                            SetStatusText($"Failed: {ex.Message}");
                            SetCurveEdited(true); // offers the retry
                        }
                    });
                    return;
                }
                finally
                {
                    _ecSemaphore.Release();
                }

                // Check cancellation before UI update
                if (_pageCts.IsCancellationRequested)
                {
                    return;
                }

                Dispatcher.Invoke(() =>
                {
                    if (_isUnloaded) return;
                    SetStatusText(LocalizationService.Get("Fan curve applied"));
                    UpdateBanner();
                });
            });
        }

        private void btnRestore_Click(object sender, RoutedEventArgs e)
        {
            if (_fan is null) return;

            // Restoring acts on the fans, so it resets the live fan profile.
            ShowCooling(PresetProfiles.CurrentVariant);

            SetStatusText(LocalizationService.Get("Restoring auto mode..."));

            _ = Task.Run(async () =>
            {
                try
                {
                    await _ecSemaphore.WaitAsync(_pageCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                try
                {
                    await _fan!.RestoreAutoControlAsync().ConfigureAwait(false);
                }
                finally
                {
                    _ecSemaphore.Release();
                }

                if (_pageCts.IsCancellationRequested) return;

                Dispatcher.Invoke(() =>
                {
                    if (_isUnloaded) return;
                    ReadFanRpm();
                    SetStatusText(LocalizationService.Get("Auto mode restored"));

                    // Back to separate Balanced curves; the user's own profiles stay in the list.
                    var settings = LoadShown();
                    settings.UnifiedMode = false;
                    settings.UnifiedPreset = "Balanced";
                    settings.CpuPreset = "Balanced";
                    settings.GpuPreset = "Balanced";
                    FanControlSettingsService.Save(settings);
                    LoadShownProfile(settings);
                });
            });
        }

        #endregion

        #region Turbo

        private void tsTurbo_Checked(object sender, RoutedEventArgs e)
        {
            if (_fan is null) return;

            // Reflection only — the page syncs the toggle to the EC's real state.
            if (_loadingSettings) return;

            // Turbo acts on the fans; its Smart Fan bookkeeping is the live profile's.
            ShowCooling(PresetProfiles.CurrentVariant);

            // Remember whether Smart Fan Mode was active so we can restore it
            // when Turbo is disabled. Do NOT overwrite the persisted setting —
            // only track in-memory so the toggle survives the Turbo session.
            _smartFanWasActiveBeforeTurbo = tsSmartFanMode.IsChecked == true;

            // Stop smart fan mode if active — turbo and smart fan are mutually exclusive
            _smartFanControl?.Stop();
            if (_smartFanWasActiveBeforeTurbo)
            {
                _loadingSettings = true;
                tsSmartFanMode.IsChecked = false;
                _loadingSettings = false;

                // Do NOT persist EcSmartFanMode = false — we want to restore it
                // when Turbo is disabled. Just stop the control loop in-memory.
            }

            SetStatusText(LocalizationService.Get("Enabling turbo mode..."));
            SetTurboSwitchColor(true);

            _ = Task.Run(async () =>
            {
                try
                {
                    await _ecSemaphore.WaitAsync(_pageCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                try
                {
                    await _fan!.ToggleTurboAsync();
                }
                catch (Exception ex)
                {
                }
                finally
                {
                    _ecSemaphore.Release();
                }

                if (_pageCts.IsCancellationRequested)
                {
                    return;
                }

                Dispatcher.Invoke(() =>
                {
                    if (_isUnloaded) return;
                    SetStatusText(LocalizationService.Get("Turbo mode ENABLED — fans at max duty"));
                    ReadFanRpm();
                });
            });
        }

        private void tsTurbo_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_fan is null) return;

            // Reflection only — the page syncs the toggle to the EC's real state.
            if (_loadingSettings) return;

            // Restart smart fan mode if it was active before turbo was enabled.
            // Use the in-memory flag instead of persisted settings because Turbo
            // no longer overwrites EcSmartFanMode to false.
            if (_smartFanWasActiveBeforeTurbo)
            {
                _loadingSettings = true;
                tsSmartFanMode.IsChecked = true;
                _loadingSettings = false;
                _smartFanWasActiveBeforeTurbo = false;

                var settings = LoadShown();

                if (_smartFanControl == null)
                {
                    _smartFanTempProvider = new FlydigiTemperatureProvider();
                    var curve = GetActiveCurve();
                    var temps = GetActiveTemperatures();
                    _smartFanControl = new EcSmartFanControl(
                        _fan,
                        _smartFanTempProvider,
                        settings,
                        curve,
                        temps);

                    _smartFanControl.TemperatureUpdated += (s, ev) =>
                    {
                        // Status text update removed — keep the "Smart Fan Mode enabled"
                        // message static instead of spamming temperature/duty updates.
                    };
                }

                _smartFanControl.UpdateCurve(GetActiveCurve(), GetActiveTemperatures());
                _smartFanControl.UpdateSettings(settings);
                _smartFanControl.Start();
            }

            SetStatusText(LocalizationService.Get("Disabling turbo mode..."));

            _ = Task.Run(async () =>
            {
                try
                {
                    await _ecSemaphore.WaitAsync(_pageCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                try
                {
                    await _fan!.ToggleTurboAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                }
                finally
                {
                    _ecSemaphore.Release();
                }

                if (_pageCts.IsCancellationRequested)
                {
                    return;
                }

                Dispatcher.Invoke(() =>
                {
                    if (_isUnloaded) return;
                    SetStatusText(LocalizationService.Get("Turbo mode DISABLED — previous settings restored"));
                    SetTurboSwitchColor(false);
                    ReadFanRpm();
                });
            });
        }

        /// <summary>
        /// Reflects the EC's real turbo state in the toggle. The toggle starts unset on
        /// every navigation, so a stale local default would claim a mode the fans are
        /// not in (field report 2026-11-02: locked page with Turbo shown as ON).
        /// </summary>
        private async Task SyncTurboFromEcAsync()
        {
            if (_fan is null) return;

            bool turbo;
            try
            {
                turbo = (await _fan.GetStatusAsync()).TurboActive;
            }
            catch
            {
                return; // engine unreachable — leave the toggle alone
            }

            if (_isUnloaded) return;

            _loadingSettings = true;
            tsTurbo.IsChecked = turbo;
            _loadingSettings = false;
            SetTurboSwitchColor(turbo);
        }

        /// <summary>
        /// Sets an intense red color on the turbo toggle switch when enabled,
        /// disregarding the system theme's accent color.
        /// </summary>
        private void SetTurboSwitchColor(bool isOn)
        {
            if (isOn)
            {
                // Intense red that stands out regardless of theme
                tsTurbo.Foreground = new SolidColorBrush(Color.FromRgb(255, 30, 30));
            }
            else
            {
                // ClearValue removes the local value so the XAML DynamicResource
                // binding kicks back in. Setting to null doesn't work — it falls
                // through to the parent's inherited Foreground (black).
                tsTurbo.ClearValue(Control.ForegroundProperty);
            }
        }

        #endregion

       #region Smart Fan Mode

        private void tsSmartFanMode_Checked(object sender, RoutedEventArgs e)
        {
            if (_fan is null) return;

            // Skip if triggered by ApplySettings during startup
            if (_loadingSettings) return;

            var settings = LoadShown();
            settings.EcSmartFanMode = true;
            FanControlSettingsService.Save(settings);
            SmartFanCard.IsExpanded = true;

            // The other cooling's profile runs its loop when its cooling is attached.
            if (!ShownIsLive) return;

            // Stop turbo mode if active — smart fan mode and turbo are mutually exclusive
            if (tsTurbo.IsChecked == true)
            {
                tsTurbo.IsChecked = false;
            }

            // Use the app-scoped singleton — may already be running from
            // DashboardViewModel startup or MainWindow resume.
            var curve = GetActiveCurve();
            var temps = GetActiveTemperatures();

            // If no provider yet, create one (needed for first call to GetOrCreate)
            if (_smartFanTempProvider == null)
                _smartFanTempProvider = new FlydigiTemperatureProvider();

            _smartFanControl = EcSmartFanControl.GetOrCreate(
                _fan,
                _smartFanTempProvider,
                settings,
                curve,
                temps);

            // Subscribe to temperature updates (safe to add multiple times,
            // but we only want one subscription per page lifetime)
            if (!_smartFanControl.HasTemperatureSubscribers)
            {
                _smartFanControl.TemperatureUpdated += (s, ev) =>
                {
                    // Status text update removed — keep the "Smart Fan Mode enabled"
                    // message static instead of spamming temperature/duty updates.
                };
            }

            // Update curve and settings, then start (idempotent if already running)
            _smartFanControl.UpdateCurve(GetActiveCurve(), GetActiveTemperatures());
            _smartFanControl.UpdateSettings(settings);
            _smartFanControl.Start();

            SetStatusText("Smart Fan Mode enabled");
        }

        private void tsSmartFanMode_Unchecked(object sender, RoutedEventArgs e)
        {
            // Skip if triggered by ApplySettings during startup
            if (_loadingSettings) return;

            // Collapse the card
            SmartFanCard.IsExpanded = false;

            var settings = LoadShown();
            settings.EcSmartFanMode = false;
            FanControlSettingsService.Save(settings);

            if (!ShownIsLive) return;

            // Stop the smart fan control loop and clear the singleton
            EcSmartFanControl.ClearInstance();
            _smartFanControl = null;

            // Re-apply the normal fan curves so the EC stops using the flat
            // smart fan tables and returns to the user's active curve.
            ApplyCurveInBackground();

            SetStatusText("Smart Fan Mode disabled");
        }

        private void cbxSmartFanTempSource_SelectionChanged(object sender, EventArgs e)
        {
            if (cbxSmartFanTempSource.SelectedItem is not System.Windows.Controls.ComboBoxItem item)
                return;

            var source = item.Tag switch
            {
                string name => name.ToLowerInvariant() switch
                {
                    "cpu" => "cpu",
                    "gpu" => "gpu",
                    _ => "max",
                },
                int code => code == 1 ? "cpu" : code == 2 ? "gpu" : "max",
                _ => "max",
            };

            var settings = LoadShown();
            settings.EcSmartFanTempSource = source;
            FanControlSettingsService.Save(settings);

            // Update smart control if active
            if (_smartFanControl != null && ShownIsLive)
            {
                _smartFanControl.TempSource = source;
                _smartFanControl.UpdateSettings(settings);
            }
        }

        /// <summary>
        /// If the user clicked the chevron (not the toggle), sync the toggle to match.
        /// </summary>
        private void SmartFanCard_Expanded(object sender, RoutedEventArgs e)
        {
            if (tsSmartFanMode.IsChecked != true)
            {
                tsSmartFanMode.IsChecked = true;
            }
        }

        /// <summary>
        /// If the user clicked the chevron (not the toggle), sync the toggle to match.
        /// </summary>
        private void SmartFanCard_Collapsed(object sender, RoutedEventArgs e)
        {
            if (tsSmartFanMode.IsChecked != false)
            {
                tsSmartFanMode.IsChecked = false;
            }
        }

        private void SmartFanCard_Loaded(object sender, RoutedEventArgs e)
        {
            // Hide the chevron so clicking the header still toggles but the arrow is invisible (same pattern as UnifiedCard)
            Application.Current.Dispatcher.BeginInvoke(
                (Action)(() =>
                {
                    var toggle = SmartFanCard.Template?.FindName("ExpanderToggleButton", SmartFanCard) as ToggleButton;
                    if (toggle?.Template is not null)
                    {
                        var chevronGrid = toggle.Template.FindName("ChevronGrid", toggle) as FrameworkElement;
                        if (chevronGrid is not null)
                        {
                            chevronGrid.Visibility = Visibility.Collapsed;
                            return;
                        }
                    }

                    WalkAndHideChevron(SmartFanCard);
                }),
                DispatcherPriority.Loaded);
        }

        /// <summary>
        /// Hands the curve in use to the running smart fan control.
        /// Safe to call when smart fan mode is inactive (no-op).
        /// </summary>
        private void UpdateSmartFanCurve()
        {
            if (ShownIsLive)
                _smartFanControl?.UpdateCurve(GetActiveCurve(), GetActiveTemperatures());
        }

        /// <summary>The curve Smart Fan Mode runs: the unified one, or the CPU's in split mode.</summary>
        private EcFanCurve GetActiveCurve() => ActiveSlots[0].Curve;

        private int[] GetActiveTemperatures() => ActiveSlots[0].Temperatures;
        #endregion

        #region Reset Fan State

        private void btnResetFanState_Click(object sender, RoutedEventArgs e)
        {
            if (_fan is null) return;

            SetStatusText(LocalizationService.Get("Resetting fan state..."));

            _ = Task.Run(async () =>
            {
                try
                {
                    await _ecSemaphore.WaitAsync(_pageCts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                try
                {
                    await _fan!.ResetStateAsync().ConfigureAwait(false);
                }
                finally
                {
                    _ecSemaphore.Release();
                }

                if (_pageCts.IsCancellationRequested) return;

                Dispatcher.Invoke(() =>
                {
                    if (_isUnloaded) return;
                    if (tsTurbo.IsChecked == true)
                    {
                        tsTurbo.IsChecked = false;
                        SetTurboSwitchColor(false);
                    }

                    SetStatusText(LocalizationService.Get("Fan state reset — fans at 100%"));
                    ReadFanRpm();
                });
            });
        }

        #endregion

        #region Page Lifecycle

        private void UnifiedCard_Loaded(object sender, RoutedEventArgs e)
        {
            // Defer until template is fully applied
            Application.Current.Dispatcher.BeginInvoke(
                (Action)(() =>
                {
                    // Find the ExpanderToggleButton template part, then locate the chevron inside it
                    var toggle = UnifiedCard.Template?.FindName("ExpanderToggleButton", UnifiedCard) as ToggleButton;
                    if (toggle?.Template is not null)
                    {
                        // The chevron grid lives inside the toggle button's template
                        var chevronGrid = toggle.Template.FindName("ChevronGrid", toggle) as FrameworkElement;
                        if (chevronGrid is not null)
                        {
                            chevronGrid.Visibility = Visibility.Collapsed;
                            return;
                        }
                    }

                    // Fallback: walk visual tree for the first SymbolIcon (the chevron)
                    WalkAndHideChevron(UnifiedCard);
                }),
                DispatcherPriority.Loaded);
        }

        private void WalkAndHideChevron(DependencyObject parent)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is Wpf.Ui.Controls.SymbolIcon)
                {
                    ((FrameworkElement)child).Visibility = Visibility.Collapsed;
                    return;
                }
                WalkAndHideChevron(child);
            }
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            _isUnloaded = false;

            // Replace the canceled token source first, so an early return below still
            // leaves the page with a live token (background work would otherwise cancel).
            _pageCts.Dispose();
            _pageCts = new CancellationTokenSource();

            // Availability is probed here, not in the constructor: this runs on the UI
            // thread but can await, so a starting service never freezes the window.
            bool uniwillAvailable = false;
            if (_fan is not null && _engine is not null)
            {
                try
                {
                    uniwillAvailable = await _engine.IsHardwareAvailableAsync().ConfigureAwait(true);
                }
                catch
                {
                    uniwillAvailable = false;
                }
            }

            if (!uniwillAvailable)
            {
                SetStatusText(LocalizationService.Get("EC hardware not available"));
                UniwillAvailable.Visibility = Visibility.Collapsed;
                UniwillUnavailable.Visibility = Visibility.Visible;
                return;
            }

            SetStatusText(LocalizationService.Get("Ready"));
            UniwillAvailable.Visibility = Visibility.Visible;
            UniwillUnavailable.Visibility = Visibility.Collapsed;

            // Reload settings from disk — the Presets page may have changed
            // the fan curve while we were unloaded (e.g., applying a power
            // profile maps to a fan preset). Reloading keeps the UI in sync.
            // It opens on the fan profile for the cooling attached now.
            _shown = PresetProfiles.CurrentVariant;
            var settings = LoadShown();
            LoadShownProfile(settings);

            _statusTimer?.Start();

            // Re-apply override state on every navigation back to this page.
            // The DeviceApplier event only fires when the state *changes*, so if we
            // navigated away while override was active (Unloaded hid the snackbar),
            // we need to restore the overlay + snackbar on return.
            bool isOverridden = _deviceApplier.IsEcFanOverridden;
            ApplyOverrideState(isOverridden);

            // Re-read the EC manual-control gate on navigation too — a preset may have
            // been applied while this page was hidden, and the event only fires on change.
            _deviceApplier.SyncManualControlLock();
            ApplyStockPresetState(_deviceApplier.IsManualControlLocked);

            // Reflect the EC's turbo bit instead of the toggle's local default.
            _ = SyncTurboFromEcAsync();

            // NOTE: Fan curve auto-apply is handled in DashboardViewModel.OnNavigatedToAsync
            // (the app always launches on Dashboard). This page does not auto-apply on
            // navigation — the user explicitly applies with the Apply button.

            // Acquire hardware monitoring lease on a background thread to avoid
            // blocking the UI while LibreHardwareMonitor probes hardware.
            // NOTE: Do NOT hold _ecSemaphore during Acquire — it probes hardware
            // sensors (not the EC) and can block for seconds, which would deadlock
            // all fan control operations waiting on the semaphore.
            if (_monitoringLease is null)
            {
                _ = Task.Run(() =>
                {
                    _monitoringLease = _hardwareMonitoring.Acquire(
                        HardwareMonitoringCategory.Cpu |
                        HardwareMonitoringCategory.Gpu);
                });
            }

            // Restart Smart Fan Mode if it was active before navigation away - unless a
            // stock preset owns the fans. It hands them to the firmware and locks this
            // page; restarting the poller anyway wrote the page's curve over the preset
            // (field, 2026-11-10: a stock/office boot ran the page's Full Speed curve).
            if (settings.EcSmartFanMode && _fan is not null && !_deviceApplier.IsManualControlLocked)
            {
                // If no provider yet, create one
                if (_smartFanTempProvider == null)
                    _smartFanTempProvider = new FlydigiTemperatureProvider();

                var curve = GetActiveCurve();
                var temps = GetActiveTemperatures();

                _smartFanControl = EcSmartFanControl.GetOrCreate(
                    _fan,
                    _smartFanTempProvider,
                    settings,
                    curve,
                    temps);

                // Subscribe to temperature updates if not already subscribed
                if (!_smartFanControl.HasTemperatureSubscribers)
                {
                    _smartFanControl.TemperatureUpdated += (s, ev) =>
                    {
                        // Status text update removed — keep the "Smart Fan Mode enabled"
                        // message static instead of spamming temperature/duty updates.
                    };
                }

                _smartFanControl.UpdateCurve(GetActiveCurve(), GetActiveTemperatures());
                _smartFanControl.UpdateSettings(settings);
                _smartFanControl.Start();

                // Restore toggle state and expand the card
                _loadingSettings = true;
                tsSmartFanMode.IsChecked = true;
                SmartFanCard.IsExpanded = true;
                _loadingSettings = false;
            }
        }

        private void Page_Unloaded(object? sender, EventArgs e)
        {
            _isUnloaded = true;
            _statusTimer?.Stop();

            // Hide adaptive snackbar
            HideAdaptiveSnackbar();
            HideStockPresetSnackbar();

            // Stop Smart Fan Mode polling loop (EC tables remain as safety net)
            _smartFanControl?.Stop();

            // Keep the hardware monitoring lease alive. Disposing it closes the
            // LibreHardwareMonitor Computer instance, forcing a full hardware re-probe
            // on the next navigation back. The lease stays active until app exit
            // (DI container teardown). The _statusTimer is already stopped above, so
            // no polling happens while the page is invisible.

            // Signal all waiting tasks to cancel.
            _pageCts.Cancel();

            // NOTE: Do NOT call RestoreAutoFanControl() here.
            // The user's fan curve should persist across app shutdowns.
            // On next startup, the curve is auto-applied in Page_Loaded.
        }

        #endregion
    }
}
