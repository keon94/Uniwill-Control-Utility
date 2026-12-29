using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        private bool _loadingSettings = true; // until the first load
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
        private bool _isUnloaded = true;

        // The fan profile the page shows and edits: Air or Water. Only the one for the
        // cooling attached now is live; the other is only saved on Apply and reaches the fans
        // when its cooling does (a cooler change re-applies the preset, and with it the
        // fan profile).
        private CoolingVariant _shown;
        private bool ShownIsLive => _shown == PresetProfiles.CurrentVariant;

        // What the page shows and edits. Nothing of it runs or is saved until Apply; Undo goes
        // back to the settings it started from. Turbo and the Reset and Restore buttons are
        // actions on the fans, not settings, and act at once.
        private FanControlSettings _draft = new();
        private FanControlSettings _applied = new();
        private readonly List<CurveProfileRename> _renames = new();
        private bool _applyFailed;

        /// <summary>The curves in use: the applied ones or, while it overrides them, Adaptive Mode's.</summary>
        private (EcFanCurve Cpu, EcFanCurve Gpu, int[] CpuTemps, int[] GpuTemps) _running = new FanControlSettings().ActiveCurves();

        /// <summary>The shown profile as saved, with its default thresholds spelled out for the editors.</summary>
        private FanControlSettings LoadShown()
        {
            static int[] OrDefault(int[]? temps) =>
                temps?.Length == EcFanCurve.ZoneCount ? temps : (int[])EcFanCurve.DefaultTemperatures.Clone();

            FanControlSettings settings = FanControlSettingsService.Load(_shown);
            settings.UnifiedTempThresholds = OrDefault(settings.UnifiedTempThresholds);
            settings.CpuTempThresholds = OrDefault(settings.CpuTempThresholds);
            settings.GpuTempThresholds = OrDefault(settings.GpuTempThresholds);
            return settings;
        }

        private readonly CurveSlot _unifiedSlot;
        private readonly CurveSlot _cpuSlot;
        private readonly CurveSlot _gpuSlot;

        /// <summary>The curves shown: the unified one, or the CPU and GPU pair.</summary>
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

            _unifiedSlot = new CurveSlot(UnifiedPicker, FanCurveEditor, s => s.UnifiedPreset, (s, name) => s.UnifiedPreset = name, s => s.UnifiedTempThresholds, (s, temps) => s.UnifiedTempThresholds = temps);
            _cpuSlot = new CurveSlot(CpuPicker, CpuFanCurveEditor, s => s.CpuPreset, (s, name) => s.CpuPreset = name, s => s.CpuTempThresholds, (s, temps) => s.CpuTempThresholds = temps);
            _gpuSlot = new CurveSlot(GpuPicker, GpuFanCurveEditor, s => s.GpuPreset, (s, name) => s.GpuPreset = name, s => s.GpuTempThresholds, (s, temps) => s.GpuTempThresholds = temps);

            // Subscribe to DeviceApplier override events
            _deviceApplier.EcFanOverrideChanged += OnEcFanOverrideChanged;
            _deviceApplier.EcFanPresetApplied += OnEcFanPresetApplied;
            _deviceApplier.ManualControlLockChanged += OnManualControlLockChanged;

            // Subscribe to settings changes from external callers (e.g., tray menu)
            // so the page UI stays in sync when the user changes settings from niTray.
            FanControlSettingsService.SettingsChanged += OnFanSettingsChanged;
            PresetFans.OnFirmwareChanged += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                UpdateBanner();
                ShowPending();
            });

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
                LoadDraft();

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
        /// Settings changed elsewhere (a preset, the tray menu) replace what the page shows, an
        /// unapplied edit included. The other side already ran them; the page only follows with
        /// its Smart Fan loop. This page's own saves come through here too, and change nothing.
        /// </summary>
        private void OnFanSettingsChanged(object? sender, EventArgs e)
        {
            // Page_Loaded reloads a page that is not shown; an override lift, an overridden one.
            if (_isUnloaded || _deviceApplier.IsEcFanOverridden) return;

            Dispatcher.Invoke(() =>
            {
                if (LoadShown().HasSameValues(_applied)) return;

                bool smartFanWasOn = _applied.EcSmartFanMode;
                LoadDraft();
                if (!ShownIsLive || _applied.EcSmartFanMode == smartFanWasOn) return;

                if (_applied.EcSmartFanMode)
                    StartSmartFan();
                else
                    StopSmartFan();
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

                CurveSlot cpu = ActiveSlots[0], gpu = ActiveSlots[^1];
                _running = (cpu.Editor.GetCurve(), gpu.Editor.GetCurve(), cpu.Editor.Temperatures, gpu.Editor.Temperatures);
                _running.Cpu.Name = _running.Gpu.Name = e.PresetName;
                UpdateBanner();
                _smartFanControl?.UpdateCurve(_running.Cpu, _running.CpuTemps);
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
                case BannerState.Firmware:
                    newSeverity = Wpf.Ui.Controls.InfoBarSeverity.Informational;
                    newMessage = LocalizationService.Get(
                        "The firmware runs the fans. A curve applied here runs until the next preset.");
                    break;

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
            Firmware,
            FanOff,
            ZeroApplied,
            LowCurve
        }

        /// <summary>The live settings shown are not on the fans: the firmware runs them.</summary>
        private bool ShownIsIdle => PresetFans.OnFirmware && ShownIsLive && !_deviceApplier.IsManualControlLocked;

        private BannerState GetBannerState()
        {
            if (ShownIsIdle)
                return BannerState.Firmware;

            EcFanCurve[] running = { _running.Cpu, _running.Gpu };
            if (running.Any(curve => curve.Name == "Off"))
                return BannerState.FanOff;

            // Zone 0 is always 0, so only zones 1-10 of the user's own curves are judged.
            int[] highestDuties = running
                .Where(curve => !EcFanCurve.IsDefault(curve.Name))
                .Select(curve => curve.Duties.Skip(1).Max())
                .ToArray();

            if (highestDuties.Length == running.Length && highestDuties.All(duty => duty == 0))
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

        /// <summary>Starts over from the saved settings, dropping what was not applied.</summary>
        private void LoadDraft()
        {
            _applied = LoadShown();
            _draft = LoadShown();
            _renames.Clear();
            _running = _applied.ActiveCurves();
            _applyFailed = false;
            ShowDraft();

            Style? normal = FindResource("ProfileButtonStyle") as Style;
            Style? active = FindResource("ProfileButtonActiveStyle") as Style;
            btnAirFans.Style = _shown == CoolingVariant.Air ? active : normal;
            btnWaterFans.Style = _shown == CoolingVariant.Water ? active : normal;

            UpdateBanner();
        }

        private void ShowDraft()
        {
            _loadingSettings = true;
            try
            {
                FillControls(_draft);
            }
            finally
            {
                _loadingSettings = false;
            }
            ShowPending();
        }

        /// <summary>Enables Apply and Undo while the page shows something other than the applied settings.</summary>
        private void ShowPending()
        {
            bool changed = !_draft.HasSameValues(_applied);
            btnUndo.IsEnabled = changed;
            btnApply.IsEnabled = changed || _applyFailed || ShownIsIdle; // not on the fans yet, though saved
            if (changed)
                SetStatusText(LocalizationService.Get("Ready")); // no longer "applied"
        }

        private void FillControls(FanControlSettings settings)
        {
            // All three, so the hidden ones hold their thresholds too.
            foreach (CurveSlot slot in new[] { _unifiedSlot, _cpuSlot, _gpuSlot })
                slot.Show(settings);

            if (settings.UnifiedMode)
            {
                tsUnifiedCurve.IsChecked = true;
                UnifiedCard.IsExpanded = true;
                SplitCurvePanel.Visibility = Visibility.Collapsed;
                UnifiedTempsCard.Visibility = Visibility.Visible;
                SmartFanCard.Visibility = Visibility.Visible;
            }
            else
            {
                tsUnifiedCurve.IsChecked = false;
                UnifiedCard.IsExpanded = false;
                SplitCurvePanel.Visibility = Visibility.Visible;
                UnifiedTempsCard.Visibility = Visibility.Collapsed;
                SmartFanCard.Visibility = Visibility.Collapsed;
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

            PopulateTempGrid(ugUnifiedTemps, ugUnifiedTempInputs, _unifiedSlot);
            PopulateTempGrid(ugCpuTemps, ugCpuTempInputs, _cpuSlot);
            PopulateTempGrid(ugGpuTemps, ugGpuTempInputs, _gpuSlot);
        }

        private void btnAirFans_Click(object sender, RoutedEventArgs e) => ShowCooling(CoolingVariant.Air);
        private void btnWaterFans_Click(object sender, RoutedEventArgs e) => ShowCooling(CoolingVariant.Water);

        /// <summary>Shows the other cooling's fan profile.</summary>
        private void ShowCooling(CoolingVariant cooling)
        {
            if (cooling == _shown) return;

            _shown = cooling;
            LoadDraft();
        }

        private void PopulateTempGrid(UniformGrid labelsGrid, UniformGrid inputsGrid, CurveSlot slot)
        {
            int[] temps = slot.Editor.Temperatures;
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
                };
                int zone = i;
                textBox.TextChanged += (_, _) => EditTemperature(slot, zone, textBox.Text);
                // Blank text gives way to the value the page took from it.
                textBox.LostKeyboardFocus += (_, _) => textBox.Text = slot.Editor.Temperatures[zone].ToString();
                inputsGrid.Children.Add(textBox);
            }
        }

        private void EditTemperature(CurveSlot slot, int zone, string text)
        {
            if (!int.TryParse(text, out int value)) return;

            int[] temps = (int[])slot.Editor.Temperatures.Clone();
            temps[zone] = Math.Clamp(value, 0, 127);
            slot.Editor.Temperatures = temps;
            ChangeDraft(draft => slot.StoreTemperatures(draft, temps));
        }

        /// <summary>Reset unified temperature thresholds to XMG Control Center defaults.</summary>
        private void btnResetUnifiedTemps_Click(object sender, RoutedEventArgs e)
        {
            ResetTempsToDefault(_unifiedSlot);
        }

        /// <summary>Reset CPU temperature thresholds to XMG Control Center defaults.</summary>
        private void btnResetCpuTemps_Click(object sender, RoutedEventArgs e)
        {
            ResetTempsToDefault(_cpuSlot);
        }

        /// <summary>Reset GPU temperature thresholds to XMG Control Center defaults.</summary>
        private void btnResetGpuTemps_Click(object sender, RoutedEventArgs e)
        {
            ResetTempsToDefault(_gpuSlot);
        }

        private void ResetTempsToDefault(CurveSlot slot) =>
            ChangeCurves(draft => slot.StoreTemperatures(draft, (int[])EcFanCurve.DefaultTemperatures.Clone()));

        #endregion

        #region Curve Profiles

        /// <summary>One curve of the page: its picker, its editor and the settings behind them.</summary>
        private sealed class CurveSlot
        {
            private readonly Func<FanControlSettings, string> _selection;
            private readonly Action<FanControlSettings, string> _select;
            private readonly Func<FanControlSettings, int[]?> _temperatures;
            private readonly Action<FanControlSettings, int[]> _storeTemperatures;

            public CurveProfilePicker Picker { get; }
            public EcFanCurveEditor Editor { get; }

            /// <summary>
            /// The profile the editor holds; null before the first load and while Adaptive Mode
            /// shows a curve that is no profile of this page.
            /// </summary>
            public string? Shown { get; private set; }

            public CurveSlot(CurveProfilePicker picker, EcFanCurveEditor editor,
                Func<FanControlSettings, string> selection, Action<FanControlSettings, string> select,
                Func<FanControlSettings, int[]?> temperatures, Action<FanControlSettings, int[]> storeTemperatures)
            {
                Picker = picker;
                Editor = editor;
                _selection = selection;
                _select = select;
                _temperatures = temperatures;
                _storeTemperatures = storeTemperatures;
            }

            public void SelectIn(FanControlSettings settings, string name) => _select(settings, name);

            public void StoreTemperatures(FanControlSettings settings, int[] temperatures) =>
                _storeTemperatures(settings, temperatures);

            public void Show(FanControlSettings settings)
            {
                Shown = _selection(settings);
                Picker.Show(EcFanCurve.DefaultNames, settings.CustomCurves.Select(c => c.Name), Shown);
                Editor.Temperatures = _temperatures(settings) ?? EcFanCurve.DefaultTemperatures;
                Editor.SetCurve(settings.CurveOf(Shown));
                Editor.IsReadOnly = EcFanCurve.IsDefault(Shown);
            }

            public void ShowOverride(EcFanCurve curve)
            {
                Shown = null;
                Picker.Show(EcFanCurve.DefaultNames, Enumerable.Empty<string>(), curve.Name);
                Editor.SetCurve(curve);
                Editor.IsReadOnly = true;
            }
        }

        private void ChangeDraft(Action<FanControlSettings> change)
        {
            if (_loadingSettings) return;
            change(_draft);
            ShowPending();
        }

        /// <summary>For a change that also alters what the pickers and editors show.</summary>
        private void ChangeCurves(Action<FanControlSettings> change)
        {
            if (_loadingSettings) return;
            change(_draft);
            ShowDraft();
        }

        private void OnCurveEdited(CurveSlot slot)
        {
            if (slot.Shown is not { } name) return;

            // CPU and GPU may share one custom profile: both editors show the edit.
            foreach (CurveSlot other in ActiveSlots.Where(s => s != slot && s.Shown == name))
                other.Editor.SetCurve(slot.Editor.GetCurve());

            ChangeDraft(draft => draft.StoreCustomDuties(name, slot.Editor.GetCurve().Duties));
        }

        private void SelectProfile(CurveSlot slot, string name) =>
            ChangeCurves(draft => slot.SelectIn(draft, name));

        /// <summary>A new profile starts as a copy of the curve shown, and is selected.</summary>
        private void AddProfile(CurveSlot slot, string name) =>
            ChangeCurves(draft =>
            {
                draft.CustomCurves.Add(new CustomFanCurve(name, slot.Editor.GetCurve().Duties));
                slot.SelectIn(draft, name);
            });

        private void RenameProfile(CurveProfileRename rename)
        {
            _renames.Add(rename);
            ChangeCurves(draft => draft.RenameCustomCurve(rename.From, rename.To));
        }

        private void DeleteProfile(string name) =>
            ChangeCurves(draft => draft.RemoveCustomCurve(name));

        #endregion

        #region Unified Curve

        private void tsUnifiedCurve_Checked(object sender, RoutedEventArgs e) => SwitchCurveMode(unified: true);

        private void tsUnifiedCurve_Unchecked(object sender, RoutedEventArgs e) => SwitchCurveMode(unified: false);

        private void SwitchCurveMode(bool unified) =>
            ChangeCurves(draft =>
            {
                draft.UnifiedMode = unified;
                if (!unified)
                    draft.EcSmartFanMode = false; // it runs the unified curve
            });

        /// <summary>A click on the card's header expands it: the toggle follows, and switches the mode.</summary>
        private void UnifiedCard_Expanded(object sender, RoutedEventArgs e) => tsUnifiedCurve.IsChecked = true;

        private void UnifiedCard_Collapsed(object sender, RoutedEventArgs e) => tsUnifiedCurve.IsChecked = false;

        #endregion

       #region Apply / Restore

        private void btnUndo_Click(object sender, RoutedEventArgs e) => LoadDraft();

        private void btnApply_Click(object sender, RoutedEventArgs e)
        {
            bool smartFanWasOn = _applied.EcSmartFanMode;
            CurveProfileRename[] renames = _renames.ToArray();

            _applied = _draft;
            FanControlSettingsService.Save(_applied);
            foreach (CurveProfileRename rename in renames)
                PresetCurves.RenameFanCurve(_shown, rename.From, rename.To);

            LoadDraft();
            RunApplied(smartFanWasOn);
        }

        /// <summary>Puts the applied settings on the fans.</summary>
        private void RunApplied(bool smartFanWasOn)
        {
            // The other cooling's profile is only stored; it reaches the fans with its cooling.
            if (!ShownIsLive)
                return;

            PresetFans.NoteCurveRuns();
            if (!_applied.EcSmartFanMode)
            {
                StopSmartFan();
                ApplyCurveInBackground();
                return;
            }

            if (tsTurbo.IsChecked == true)
            {
                // Turbo pauses the loop, which takes the new settings when Turbo ends. Turning
                // Smart Fan Mode on ends it: the two are mutually exclusive.
                if (smartFanWasOn)
                    return;
                tsTurbo.IsChecked = false;
            }
            StartSmartFan();
            SetStatusText(LocalizationService.Get("Fan curve applied"));
        }

        /// <summary>
        /// Writes the curves in use to the EC in the background.
        /// Returns immediately — the UI never blocks.
        /// </summary>
        private void ApplyCurveInBackground()
        {
            if (_fan is null)
            {
                SetStatusText("EC not available");
                return;
            }

            var (cpuCurve, gpuCurve, cpuTemps, gpuTemps) = _running;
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
                            _applyFailed = true;
                            ShowPending();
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
                    await PresetFans.HandToFirmwareAsync(_fan).ConfigureAwait(false);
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
                    LoadDraft();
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

            // Turbo acts on the fans, so the page shows the live profile. It pauses Smart Fan
            // Mode, which stays on in the settings and resumes when Turbo ends.
            ShowCooling(PresetProfiles.CurrentVariant);
            _smartFanControl?.Stop();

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

            if (ShownIsLive && _applied.EcSmartFanMode)
                StartSmartFan();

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

        private void tsSmartFanMode_Checked(object sender, RoutedEventArgs e) => SwitchSmartFan(true);

        private void tsSmartFanMode_Unchecked(object sender, RoutedEventArgs e) => SwitchSmartFan(false);

        private void SwitchSmartFan(bool on)
        {
            if (_loadingSettings) return;

            SmartFanCard.IsExpanded = on;
            ChangeDraft(draft => draft.EcSmartFanMode = on);
        }

        private void cbxSmartFanTempSource_SelectionChanged(object sender, EventArgs e) =>
            ChangeDraft(draft => draft.EcSmartFanTempSource = cbxSmartFanTempSource.SelectedIndex switch
            {
                1 => "cpu",
                2 => "gpu",
                _ => "max",
            });

        /// <summary>Runs the app-wide loop with the settings and curve in use; it may already be running.</summary>
        private void StartSmartFan()
        {
            if (_fan is null) return;

            _smartFanTempProvider ??= new FlydigiTemperatureProvider();
            _smartFanControl = EcSmartFanControl.GetOrCreate(_fan, _smartFanTempProvider, _applied, _running.Cpu, _running.CpuTemps);
            _smartFanControl.Start();
        }

        private void StopSmartFan()
        {
            EcSmartFanControl.ClearInstance();
            _smartFanControl = null;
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
                    PresetFans.NoteCurveRuns();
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
            LoadDraft();
            FanControlSettings settings = _applied;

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

            // Restart Smart Fan Mode if it was active before navigation away - unless the
            // preset handed the fans to the firmware: restarting the poller anyway wrote the
            // page's curve over the preset (field, 2026-11-10: a stock/office boot ran the
            // page's Full Speed curve).
            if (settings.EcSmartFanMode && _fan is not null && !_deviceApplier.IsManualControlLocked && !PresetFans.OnFirmware)
            {
                StartSmartFan();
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
