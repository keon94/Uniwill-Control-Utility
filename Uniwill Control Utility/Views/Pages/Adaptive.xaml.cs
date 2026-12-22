using GameLib.Core;
using GameLib;
using LibreHardwareMonitor.Hardware;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Threading;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts.Misc;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;
using Uniwill_Control_Utility.Scripts.GPUs.NVIDIA;
using GameLib.Plugin.Steam.Model;
using Windows.Gaming.Preview.GamesEnumeration;
using System.ComponentModel;
using static Uniwill_Control_Utility.Scripts.Game_Manager;
using UCU.Contracts.Capabilities;

namespace Uniwill_Control_Utility.Views.Pages
{
    public partial class Adaptive : Page
    {
        private readonly System.Windows.Threading.DispatcherTimer adaptiveMode = new System.Windows.Threading.DispatcherTimer();
        private readonly GameWindowWatcher _gameWatcher;
        private readonly GpuInventoryService gpuInventory;

        // HydroUI connection tracking
        private HydroUIService? _hydroUIService;
        private bool _hydroConnected;

        public Adaptive(GpuInventoryService gpuInventory)
        {
            this.gpuInventory = gpuInventory;
            InitializeComponent();

            IsVisibleChanged += Page_IsVisibleChanged;
            _ = Tablet.TabletDevices;
            setUp();

            adaptiveMode.Interval = TimeSpan.FromSeconds(5);
            adaptiveMode.Tick += new EventHandler(adaptive_Tick);

            _gameWatcher = new GameWindowWatcher(IsGameWindow, TimeSpan.FromMilliseconds(500));
            _gameWatcher.Changed += OnGameWindowsChanged;

            // Games are detected whichever page is open: there is one Adaptive page for the
            // app's lifetime (see PageService), and it drives the hardware off screen.
            PresetProfiles.Changed += OnPresetProfilesChanged;
            PresetProfileApplier.Applied += OnPresetApplied;
            PresetCurves.FanCurveRenamed += OnFanCurveRenamed;
            PresetCurves.CoolingCurveRenamed += OnCoolingCurveRenamed;
            _halves = new CoolingHalves(cpuTuningEditor, gpuTuningEditor,
                new HalfEditor((half, _) => frequencyWindow.Load(half), frequencyWindow.WriteTo),
                FanCurveEditor(), CoolingCurveEditor());
            spFrequency.Visibility = frequencyWindow.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
            tbFrequencyHint.Text = frequencyWindow.Hint;
            spAffinity.Visibility = corePicker.IsAvailable ? Visibility.Visible : Visibility.Collapsed;

            nudPolling.Value = 5;

            // Probe watercooler connection on a background thread.
            // Always show the card on supported hardware — the toggle and command
            // paths already guard on _hydroConnected, so a race with TryAutoConnectAsync
            // can't cause spurious writes.  Previously the card was hidden when the
            // probe ran before auto-connect completed, then never re-shown because
            // the ConnectionStateChanged subscription was never established.
            _ = Task.Run(() =>
            {
                if (!WaterCoolerHardwareDetector.IsSupportedHardware())
                    return;

                var waterCooler = App.GetService<HydroUIService>();
                bool connected = waterCooler?.IsConnected == true;

                Dispatcher.Invoke(() =>
                {
                    _hydroUIService = waterCooler;
                    _hydroConnected = connected;

                    sdHydroUI.Visibility = Visibility.Visible;
                    _hydroUIService!.ConnectionStateChanged += OnWaterCoolerConnectionStateChanged;
                    _hydroUIService.SmartModeStateChanged += OnSmartModeStateChanged;

                    ApplyFeatureVisibilityGates();
                    ReloadShownGame();
                });
            });

            UpdateFlydigiCardVisibility();


            // Show/hide EC Fan card based on Uniwill EC availability.
            // Run the hardware probe on a background thread to avoid blocking
            // the initial page render — EC register reads can take seconds.
            _ = Task.Run(() =>
            {
                bool uniwillAvailable = false;
                var engine = App.GetService<IEngineCapability>();
                if (engine is not null)
                {
                    try { uniwillAvailable = engine.IsHardwareAvailableAsync().GetAwaiter().GetResult(); }
                    catch (Exception) { /* EC not available */ }
                }

                Dispatcher.Invoke(() =>
                {
                    if (uniwillAvailable)
                        sdEcFan.Visibility = Visibility.Visible;
                    ReloadShownGame();
                });
            });

            // Probe Light Bar availability and open HID device
            _ = Task.Run(() =>
            {
                try
                {
                    _hidService = new KeyboardHidService();
                    bool lbAvailable = _hidService.Open() && _hidService.IsLightBarAvailable;

                    Dispatcher.Invoke(() =>
                    {
                        if (lbAvailable)
                            sdLightBar.Visibility = Visibility.Visible;

                        ApplyFeatureVisibilityGates();
                        ReloadShownGame();
                    });
                }
                catch (Exception) { /* HID not available */ }
            });
        }

        /// <summary>
        /// Updates the Flydigi card visibility and controls based on the currently connected device.
        /// BS1: shows fan controls only (no RGB, no Curve, max 3000 RPM).
        /// BS2+: shows all controls including RGB.
        /// No device: hides the card entirely.
        /// </summary>
        private void UpdateFlydigiCardVisibility()
        {
            // Hide card if Flydigi functionality is disabled in Settings
            if (!Settings.Default.EnableFlydigi)
            {
                sdBs2Pro.Visibility = Visibility.Collapsed;
                // Ensure override is turned off when Flydigi is disabled
                cbxBs2ProEnabled.IsChecked = false;
                if (_deviceApplier?.IsFlydigiOverridden == true)
                    _ = _deviceApplier.DisableFlydigiOverrideAsync();
                return;
            }

            var deviceType = FlydigiHardwareDetector.ConnectedDeviceType;

            if (deviceType == ConnectedDeviceType.None)
            {
                sdBs2Pro.Visibility = Visibility.Collapsed;
                return;
            }

            sdBs2Pro.Visibility = Visibility.Visible;

            bool isBs1 = deviceType == ConnectedDeviceType.BS1;
            tbBs2ProTitle.Text = LocalizationService.Get("Flydigi Cooler");

            // BS1 has no RGB — hide the RGB Mode row (the divider above it follows that row)
            if (spBs2ProRgbMode is not null)
                spBs2ProRgbMode.Visibility = isBs1 ? Visibility.Collapsed : Visibility.Visible;

            // Hide all RGB sub-controls (they are shown/hidden by UpdateBs2ProRgbUI)
            HideAllBs2ProRgbControls();

            // Derive the fan rows and every divider from the current mode ComboBoxes, so the
            // card cannot be revealed with a selected mode whose row is still hidden.
            UpdateBs2ProModeUI();
            SyncBs2ProDividers();

            if (isBs1)
            {
                // BS1 supports Curve (Auto) via app-localized FlydigiBs1SmartControl — keep all 3 fan modes.
                nudBs2ProRpm.Maximum = MaxRpmBs1;
                sdBs2ProRpm.Maximum = MaxRpmBs1;
                if (nudBs2ProRpm.Value > MaxRpmBs1)
                    nudBs2ProRpm.Value = MaxRpmBs1;
            }
            else
            {
                nudBs2ProRpm.Maximum = MaxRpmBs2;
                sdBs2ProRpm.Maximum = MaxRpmBs2;
            }
        }

        /// <summary>Hides all RGB sub-controls (color picker, brightness, speed, info rows).
        /// Dividers are not touched here: <see cref="SyncBs2ProDividers"/> derives them from
        /// whichever rows end up visible.</summary>
        private void HideAllBs2ProRgbControls()
        {
            if (spBs2ProRgbOff is not null)
                spBs2ProRgbOff.Visibility = Visibility.Collapsed;
            if (spBs2ProRgbColorPicker is not null)
                spBs2ProRgbColorPicker.Visibility = Visibility.Collapsed;
            if (spBs2ProRgbBrightness is not null)
                spBs2ProRgbBrightness.Visibility = Visibility.Collapsed;
            if (spBs2ProRgbSpeed is not null)
                spBs2ProRgbSpeed.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// Keeps every divider in this card with the row it introduces: a divider is visible
        /// exactly when something below it is. Called from the mode updaters and when the
        /// card is expanded, so no state can leave an orphan rule behind.
        /// </summary>
        private void SyncBs2ProDividers()
        {
            // The fan-mode ComboBox raises SelectionChanged while the page is still being
            // built, before the controls declared after it exist.
            if (Bs2ProFanSubDivider is null || Bs2ProRgbSubDivider is null)
                return;

            Bs2ProFanSubDivider.Visibility = AnyVisible(spBs2ProGear, spBs2ProRpm, spBs2ProCurve);
            Bs2ProCurveEditorDivider.Visibility = Bs2ProCurveEditor.Visibility;
            Bs2ProRgbDivider.Visibility = spBs2ProRgbMode.Visibility;
            Bs2ProRgbSubDivider.Visibility = AnyVisible(
                spBs2ProRgbOff, spBs2ProRgbColorPicker,
                spBs2ProRgbBrightness, spBs2ProRgbSpeed);
            Bs2ProRgbStaticBrightnessDivider.Visibility = spBs2ProRgbBrightness.Visibility;
            Bs2ProRgbFlowingSpeedDivider.Visibility = spBs2ProRgbSpeed.Visibility;
        }

        private static Visibility AnyVisible(params UIElement[] rows) =>
            rows.Any(row => row.Visibility == Visibility.Visible)
                ? Visibility.Visible
                : Visibility.Collapsed;

        /// <summary>
        /// The card's content is built with the page (the named controls always exist), but
        /// its rows keep their XAML defaults until an updater runs. Expanding is the moment
        /// to derive them again: a preset may have loaded while the card was collapsed.
        /// </summary>
        private void sdBs2Pro_Expanded(object? sender, RoutedEventArgs e)
        {
            UpdateBs2ProModeUI();
            UpdateBs2ProRgbUI();
        }

        /// <summary>
        /// Hides Hydro UI and Light Bar override cards when the corresponding
        /// feature toggle is OFF in Settings. Only collapses — hardware availability
        /// controls the initial Visible state, so we never re-show here.
        /// Call from constructor (after hardware probes) and Page_Loaded.
        /// </summary>
        private void ApplyFeatureVisibilityGates()
        {
            if (!Settings.Default.EnableHydroUiNavigation && sdHydroUI.Visibility == Visibility.Visible)
            {
                sdHydroUI.Visibility = Visibility.Collapsed;
                cbxWcEnabled.IsChecked = false;
            }

            if (!Settings.Default.EnableLightBarNavigation && sdLightBar.Visibility == Visibility.Visible)
            {
                sdLightBar.Visibility = Visibility.Collapsed;
                cbxLbEnabled.IsChecked = false;
            }
        }

        /// <summary>
        /// Disables the EC fan card while the EC manual-control gate is locked. The firmware
        /// makes manual EC control and the OEM Performance-button engine mutually exclusive,
        /// so a stock preset ignores custom fan tables — only a Custom preset unlocks them.
        /// The CPU/GPU editor gates its own GPU power controls.
        /// </summary>
        private void ApplyManualControlLockGates()
        {
            sdEcFan.IsEnabled = _deviceApplier?.IsManualControlLocked != true;
        }

        private void OnManualControlLockChanged(object? sender, bool isLocked)
        {
            Dispatcher.Invoke(ApplyManualControlLockGates);
        }

        // Named constants for repeated magic strings

        // BS2 Pro fan mode identifiers
        private const string FanModeGear = "Gear";
        private const string FanModeRpm = "Rpm";
        private const string FanModeCurve = "Curve";

        // Curve profile identifiers
        private const string CurveProfileSilent = "Silent";
        private const string CurveProfileQuiet = "Quiet";
        private const string CurveProfileBalanced = "Balanced";
        private const string CurveProfilePerformance = "Performance";
        private const string CurveProfileFreezy = "Freezy";
        private const string CurveProfileCustom = "Custom";

        // BS2 Pro RGB mode identifiers
        private const string RgbModeOff = "Off";
        private const string RgbModeSmartTemp = "SmartTemp";
        private const string RgbModeStatic = "Static";
        private const string RgbModeBreathing = "Breathing";
        private const string RgbModeFlowing = "Flowing";

        // Flydigi custom curve settings file
        private const string Bs2ProSettingsFile = "bs2pro_settings.json";

        // RPM clamp bounds
        private const int MinRpm = 1300;
        private const int MaxRpmBs1 = 3000;
        private const int MaxRpmBs2 = 4000;

        // RyzenAdj curve optimizer 20-bit bias base
    
        private AdaptivePresetManager adaptivePresetManager = AdaptivePresetManager.OpenDefault(Settings.Default.Path);
        private DeviceApplier? _deviceApplier;
        private FlydigiSmartControl? _bs2ProSmartControl;
        private FlydigiTemperatureProvider? _bs2ProTempProvider;
        private FlydigiBs1SmartControl? _bs1SmartControl;
        private async void setUp()
        {
            try
            {
                // Initialize DeviceApplier for centralized device commands
                _deviceApplier = App.GetService<DeviceApplier>();
                if (_deviceApplier is not null)
                    _deviceApplier.ManualControlLockChanged += OnManualControlLockChanged;
                _ = await gpuInventory.GetSnapshotAsync();

                cbExcludeFromSwitching.IsChecked = false;

                // The startup scan ran with the base list; this page's list also carries
                // the emulator entries, so it re-scans once here.
                await Game_Manager.RefreshGameLibraryAsync("Adaptive page setup", force: true);
                RebuildGamePicker();
                btnSave.IsEnabled = true;

                if (Settings.Default.EnableAdaptiveNavigation)
                    await DetectGamesAsync(true);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed during adaptive mode setup");
            }
        }

        private string? ShownGame => cbxPowerPreset.SelectedItem as string;

        /// <summary>
        /// Whether the page shows the running game. Only then do its controls drive the hardware;
        /// another game, or none running, is edited without touching anything.
        /// </summary>
        private bool Live => AdaptiveGame.Current is { } game && game == ShownGame;

        /// <summary>
        /// Starts or stops looking for games: on for as long as the feature is on in Settings.
        /// Stopping also ends the running game's settings.
        /// </summary>
        public async Task DetectGamesAsync(bool detect)
        {
            if (detect)
            {
                _gameWatcher.Start();
                return;
            }

            _gameWatcher.Stop();
            await TuneForAsync(null);
            await RefreshRunningAppsAsync();
        }

        /// <summary>Hands the machine to a game's settings; null gives every device back to the user's own.</summary>
        private async Task TuneForAsync(string? game)
        {
            _gameMissingSince = null;
            if (game is null && AdaptiveGame.Current is null)
                return;

            DiagnosticLogger.LogInfo($"[Adaptive] tuning for: {game ?? "no game"}");
            adaptiveMode.Stop();
            AdaptiveGame.Set(game);
            if (game is not null)
                ShowRunningGame(game);

            // After an apply in flight: it stops at its next step once its game is not live.
            await _updateSemaphore.WaitAsync();
            try
            {
                await SyncOverridesAsync();
            }
            finally
            {
                _updateSemaphore.Release();
            }

            if (AdaptiveGame.Current is null)
            {
                StopBs2ProSmartControl();
                StopFlydigiBs1SmartControl();
                return;
            }

            adaptiveMode.Start();
            update();
        }

        private void ShowRunningGame(string game)
        {
            if (!cbxPowerPreset.Items.Contains(game))
                RebuildGamePicker();

            if (ShownGame == game)
                loadPreset(game);
            else
                cbxPowerPreset.SelectedItem = game;
        }

        /// <summary>Takes over the devices whose card is on for the live game, and gives back the others.</summary>
        private async Task SyncOverridesAsync()
        {
            if (_deviceApplier is not { } devices || (AdaptiveGame.Current is not null && !Live))
                return;

            bool On(System.Windows.Controls.Primitives.ToggleButton card) => Live && card.IsChecked == true;

            if (On(cbxBs2ProEnabled)) devices.EnableFlydigiOverride();
            else await devices.DisableFlydigiOverrideAsync();

            if (On(cbxWcEnabled)) devices.EnableWatercoolerOverride();
            else await devices.DisableWatercoolerOverrideAsync();

            if (On(cbxEcFanEnabled)) devices.EnableEcFanOverride();
            else await devices.DisableEcFanOverrideAsync();

            if (On(cbxKbEnabled)) devices.EnableKeyboardOverride();
            else devices.DisableKeyboardOverride();

            if (On(cbxLbEnabled)) devices.EnableLightBarOverride();
            else devices.DisableLightBarOverride();

            // Last: ending the base preset or the CPU overrides applies the user's preset again.
            bool ownPreset = AdaptiveGame.Preset is not null && !(Live && GamePresetKey is not null);
            bool ownTuning = AdaptiveGame.TunesCpuGpu && !On(cbxCpuPowerEnabled) && !On(cbxGpuTuningEnabled) && !On(cbxFrequencyEnabled);
            if (ownTuning)
            {
                _tuningApplied = default;
                AdaptiveGame.SetTunesCpuGpu(false);
            }

            if (ownPreset)
                await devices.SetGamePresetAsync(null);
            else if (ownTuning)
                await devices.DisableCpuGpuOverrideAsync();
        }

 #pragma warning disable CS0649 // Field is never assigned to — set via XAML bindings
 #pragma warning disable CS0169 // Field is never used — read by XAML bindings
        private static int CPUTemp, CPULoad, CPUClock, CPUPower, GPULoad, GPUClock, GPUMemClock;
#pragma warning restore CS0649
#pragma warning restore CS0169

        /// <summary>
        /// Updates the preset mode label in the bottom bar and the boost accent stroke.
        /// </summary>
        private void UpdateAdpPresetModeLabel(bool boostEnabled)
        {
            if (lblAdpPresetMode != null)
            {
                lblAdpPresetMode.Text = boostEnabled ? "Power Boost ON" : "";
                lblAdpPresetMode.Visibility = boostEnabled ? Visibility.Visible : Visibility.Collapsed;
            }

            // Show/hide bottom bar accent stroke
            if (AdpBottomBar != null)
            {
                if (boostEnabled)
                {
                    AdpBottomBar.BorderBrush = (System.Windows.Media.Brush)FindResource("AccentFillColorDefaultBrush");
                    AdpBottomBar.BorderThickness = new Thickness(0, 0, 0, 2);
                }
                else
                {
                    AdpBottomBar.BorderBrush = null;
                    AdpBottomBar.BorderThickness = new Thickness(0);
                }
            }
        }

        private void adaptive_Tick(object? sender, EventArgs e) => update();

        private void cbxPowerPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // With no games there is nothing to edit.
            mainCon.IsEnabled = ShownGame is not null;
            btnRemoveApp.Visibility = ShownGame is null ? Visibility.Collapsed : Visibility.Visible;

            if (ShownGame is { } game)
                loadPreset(game);
        }

        private void loadPreset(string presetName)
        {
            loadPreset(presetName, resetTracking: true);
        }

        /// <summary>A hardware check at startup revealed its card: a card loads a game's values only once shown.</summary>
        private void ReloadShownGame()
        {
            if (ShownGame is { } game)
                loadPreset(game);
        }

        #region Preset load helpers

        private void LoadWatercoolerToUI(AdaptivePreset preset)
        {
            if (Enum.TryParse<RgbState>(preset.WcRgbMode, true, out var pvLoad))
            {
                cbxWcRgbMode.SelectedIndex = GetRgbModeIndex(pvLoad);
                spWcRgbColor.Visibility = pvLoad switch
                {
                    RgbState.Static or RgbState.Breathe => Visibility.Visible,
                    _ => Visibility.Collapsed
                };
                WcRgbColorDivider.Visibility = spWcRgbColor.Visibility;
            }
            if (Enum.TryParse<RgbColor>(preset.WcRgbColor, true, out var rcLoad))
                cbxWcRgbColor.SelectedIndex = GetRgbColorIndex(rcLoad);
        }

        private void LoadBs2ProToUI(AdaptivePreset preset)
        {
            // Guard: CardExpander content is null until expanded
            if (cbxBs2ProFanMode is not null)
            {
                cbxBs2ProFanMode.SelectedIndex = GetBs2ProFanModeIndex(preset.Bs2ProFanMode);
                UpdateBs2ProModeUI();
                cbxBs2ProGear.SelectedIndex = Math.Clamp(preset.Bs2ProGear - 1, 0, 3);
                nudBs2ProRpm.Value = Math.Clamp((int)preset.Bs2ProRpm, MinRpm, MaxRpmBs2);
                cbxBs2ProCurve.SelectedIndex = GetBs2ProCurveIndex(preset.Bs2ProCurveProfileId);

                // Gap 3: Restore Flydigi custom curve points per-game
                ApplyBs2ProCurvePoints(preset.Bs2ProCurvePointsJson);

                cbxBs2ProRgbMode.SelectedIndex = GetBs2ProRgbModeIndex(preset.Bs2ProRgbMode);
                UpdateBs2ProRgbUI();
                nudBs2ProRgbR.Value = preset.Bs2ProRgbR;
                nudBs2ProRgbG.Value = preset.Bs2ProRgbG;
                nudBs2ProRgbB.Value = preset.Bs2ProRgbB;
                Bs2ProRgbColorPicker.SelectedColor = Color.FromRgb(preset.Bs2ProRgbR, preset.Bs2ProRgbG, preset.Bs2ProRgbB);
                sliderBs2ProBrightness.Value = preset.Bs2ProBrightness;
                Bs2ProRgbBrightnessValueText.Text = preset.Bs2ProBrightness.ToString();
                // Gap 2: Restore Flydigi RGB speed per-game
                if (sliderBs2ProRgbSpeed != null)
                    sliderBs2ProRgbSpeed.Value = preset.Bs2ProRgbSpeed;
                int rpm = Math.Clamp((int)preset.Bs2ProRpm, MinRpm, MaxRpmBs2);
                Bs2ProRpmValueText.Text = rpm.ToString();
                sdBs2ProRpm.Value = rpm;
            }
        }

        /// <summary>The card's switch; its curve is the halves' (<see cref="FanCurveEditor"/>).</summary>
        private void LoadEcFanToUI(AdaptivePreset preset, bool resetTracking = true)
        {
            // Only a full reload restores the switch: back on the page, or the game detected,
            // an unsaved choice stays.
            if (sdEcFan.Visibility == Visibility.Visible && resetTracking)
                cbxEcFanEnabled.IsChecked = preset.EcFanEnabled;
        }



        /// <summary>
        /// Shows the game's Air and Water halves in its cards, the half for the cooling now first.
        /// The cards edit copies in place, each its own part; Save stores them. A part never
        /// edited shows the running preset's category Defaults.
        /// </summary>
        private void LoadTuningToUI(AdaptivePreset preset)
        {
            PresetCategory running = PresetProfiles.Resolve(Settings.Default.presetProfile)?.Category ?? PresetCategory.Gaming;
            _halves.Load(CopyOf(preset.TuningAir), CopyOf(preset.TuningWater), PresetProfiles.CurrentVariant, running);
            coolingTabs.Shown = _halves.Shown;
            corePicker.Show(preset.AffinityThreads);
        }

        /// <summary>Every card writes its edits into the half left, then shows the other.</summary>
        private void coolingTabs_ShownChanged(object? sender, Models.CoolingVariant variant) => _halves.Show(variant);

        /// <summary>The other half's values in every card, written at once like any edit here.</summary>
        private void coolingTabs_CopyRequested(object? sender, Models.CoolingVariant from) => _halves.CopyFrom(from);

        /// <summary>An edit reaches the shown half at once, so the next tick applies it.</summary>
        private void frequencyWindow_Edited(object? sender, EventArgs e) => frequencyWindow.WriteTo(_halves.For(_halves.Shown));

        private static Models.CustomPreset CopyOf(Models.CustomPreset half) =>
            System.Text.Json.JsonSerializer.Deserialize<Models.CustomPreset>(System.Text.Json.JsonSerializer.Serialize(half))!;

        private void LoadSwitchesToUI(AdaptivePreset preset)
        {
            // Apply the preset's per-profile override flags only when resetTracking
            // is true (profile switch). When resetTracking is false (Page_Loaded,
            // game detection without profile change), preserve the user's current
            // checkbox edits so they aren't overwritten by the saved preset.
            if (Settings.Default.EnableFlydigi && cbxBs2ProEnabled.IsChecked != preset.Bs2ProEnabled)
                cbxBs2ProEnabled.IsChecked = preset.Bs2ProEnabled;
            if (cbxWcEnabled.IsChecked != preset.WcEnabled)
                cbxWcEnabled.IsChecked = preset.WcEnabled;
            if (cbxKbEnabled.IsChecked != preset.KbEnabled)
                cbxKbEnabled.IsChecked = preset.KbEnabled;
            if (cbxCpuPowerEnabled.IsChecked != preset.CpuTuningEnabled)
                cbxCpuPowerEnabled.IsChecked = preset.CpuTuningEnabled;
            if (cbxGpuTuningEnabled.IsChecked != preset.GpuTuningEnabled)
                cbxGpuTuningEnabled.IsChecked = preset.GpuTuningEnabled;
            if (cbxFrequencyEnabled.IsChecked != preset.FrequencyEnabled)
                cbxFrequencyEnabled.IsChecked = preset.FrequencyEnabled;
            if (cbxAffinityEnabled.IsChecked != preset.AffinityEnabled)
                cbxAffinityEnabled.IsChecked = preset.AffinityEnabled;
            if (cbxLbEnabled.IsChecked != preset.LbEnabled)
                cbxLbEnabled.IsChecked = preset.LbEnabled;
        }

        private void ResetDiffTracking()
        {
            // Reset tracking so the next update() tick re-applies everything.
            lastBs2ProFanModeText = "";
            lastBs2ProGear = 0;
            lastBs2ProRpm = 0;
            lastBs2ProRgbMode = "";
            lastBs2ProRgbR = 0;
            lastBs2ProRgbG = 0;
            lastBs2ProRgbB = 0;
            lastBs2ProBrightness = 0;

            lastWcRgbMode = RgbState.Off;
            lastWcRgbColor = RgbColor.Red;
            ResetCurveTracking();

            ResetLightingTracking();

            // CPU/GPU tuning
            _lastTuningKey = null;
        }

        #endregion

        /// <summary>
        /// Loads a preset into the UI controls.
        /// </summary>
        /// <param name="presetName">Preset to load.</param>
        /// <param name="resetTracking">If true, resets diff-tracking variables so the next update() tick re-applies everything.
        /// Set to false when loading from Page_Loaded or game detection to avoid re-sending unchanged device commands.</param>
        private void loadPreset(string presetName, bool resetTracking)
        {
            try
            {
                adaptivePresetManager = AdaptivePresetManager.OpenDefault(Settings.Default.Path);
                AdaptivePreset preset = adaptivePresetManager.GetPreset(presetName) ?? NewGamePreset();

                cbExcludeFromSwitching.IsChecked = !preset.isAutoSwitch;

                // Like the other switches, an unsaved choice outlives leaving the page.
                if (resetTracking)
                    LoadGamePresetToUI(preset);
                LoadWatercoolerToUI(preset);
                LoadBs2ProToUI(preset);
                LoadEcFanToUI(preset, resetTracking);
                LoadTuningToUI(preset);
                LoadLightingToUI(preset);

                if (resetTracking)
                {
                    LoadSwitchesToUI(preset);
                    ResetDiffTracking();
                }
                // When resetTracking is false (Page_Loaded, game detection), leave
                // tracking vars unchanged so update() won't re-send device commands
                // for values that are already applied.

                // Restart a smart control (curve mode) with the new profile. A look at another
                // game leaves the running one's alone.
                if (Live)
                {
                    StopBs2ProSmartControl();
                    StopFlydigiBs1SmartControl();
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to load adaptive preset");
            }
        }

        private void savePreset(string presetName)
        {
            try
            {
                // Load existing preset to preserve the other mode's GPU settings
                AdaptivePreset? existing = adaptivePresetManager.GetPreset(presetName);

                AdaptivePreset preset = new AdaptivePreset
                {
                    PresetEnabled = GamePresetKey is not null,
                    PresetKey = GamePresetKey,
                    FrequencyEnabled = cbxFrequencyEnabled.IsChecked ?? false,
                    AffinityEnabled = corePicker.IsAvailable && cbxAffinityEnabled.IsChecked == true,
                    AffinityThreads = corePicker.IsAvailable ? corePicker.Threads : existing?.AffinityThreads,
                    WcEnabled = cbxWcEnabled.IsChecked ?? false,
                    WcRgbMode = GetRgbModeFromIndex(cbxWcRgbMode.SelectedIndex).ToString(),
                    WcRgbColor = GetRgbColorFromIndex(cbxWcRgbColor.SelectedIndex).ToString(),
                    Bs2ProEnabled = cbxBs2ProEnabled.IsChecked ?? false,
                    Bs2ProFanMode = GetBs2ProFanModeFromIndex(cbxBs2ProFanMode.SelectedIndex),
                    Bs2ProGear = cbxBs2ProGear.SelectedIndex + 1,
                    Bs2ProRpm = (ushort)Math.Clamp((int)(nudBs2ProRpm.Value ?? 0), MinRpm, MaxRpmBs2),
                    Bs2ProCurveProfileId = GetBs2ProCurveProfileId(cbxBs2ProCurve.SelectedIndex),
                    // Gap 3: Save Flydigi custom curve points per-game
                    Bs2ProCurvePointsJson = GetBs2ProCurvePointsJson(),
                    Bs2ProRgbMode = GetBs2ProRgbModeFromIndex(cbxBs2ProRgbMode.SelectedIndex),
                    Bs2ProRgbR = (byte)(nudBs2ProRgbR.Value ?? 0),
                    Bs2ProRgbG = (byte)(nudBs2ProRgbG.Value ?? 0),
                    Bs2ProRgbB = (byte)(nudBs2ProRgbB.Value ?? 0),
                    Bs2ProBrightness = (byte)sliderBs2ProBrightness.Value,
                    // Gap 2: Save Flydigi RGB speed per-game
                    Bs2ProRgbSpeed = (byte)sliderBs2ProRgbSpeed.Value,
                    EcFanEnabled = sdEcFan.Visibility == Visibility.Visible && (cbxEcFanEnabled.IsChecked ?? false),
                    KbEnabled = cbxKbEnabled.IsChecked ?? false,
                    KbIdleTimerEnabled = false,
                    KbIdleTimerMinutes = 0,
                    Keyboard = keyboardEditor.Read(),
                    isAutoSwitch = !(cbExcludeFromSwitching.IsChecked ?? false),
                    CpuTuningEnabled = cbxCpuPowerEnabled.IsChecked ?? false,
                    GpuTuningEnabled = cbxGpuTuningEnabled.IsChecked ?? false,
                    // Light Bar
                    LbEnabled = sdLightBar.Visibility == Visibility.Visible && (cbxLbEnabled.IsChecked ?? false),
                    LightBar = lightBarEditor.Read(),
                };

                _halves.WriteShown();
                (preset.TuningAir, preset.TuningWater) = (CopyOf(_halves.Air), CopyOf(_halves.Water));

                adaptivePresetManager.SavePreset(presetName, preset);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to save adaptive preset");
            }
        }

        /// <summary>The settings a game starts with before the owner saves its own.</summary>
        /// <summary>A game starts with every card off: nothing changes for it until the user says so.</summary>
        private static AdaptivePreset NewGamePreset() =>
            new AdaptivePreset
            {
                WcEnabled = false,
                WcRgbMode = "Static",
                WcRgbColor = "Red",
                Bs2ProEnabled = false,
                Bs2ProFanMode = "Off",
                Bs2ProGear = 1,
                Bs2ProRpm = 2000,
                Bs2ProCurveProfileId = string.Empty,
                Bs2ProRgbMode = "Static",
                Bs2ProRgbR = 0,
                Bs2ProRgbG = 0,
                Bs2ProRgbB = 255,
                Bs2ProBrightness = 100,
                Bs2ProRgbSpeed = 5,
                Bs2ProCurvePointsJson = string.Empty,
                EcFanEnabled = false,
                isAutoSwitch = true,
                LbEnabled = false,
            };

        /// <summary>
        /// Adds a game or app: asks for one with Browse, or, when discovered games were removed,
        /// opens a menu that also offers to put each of them back.
        /// </summary>
        private void btnAddApp_Click(object sender, RoutedEventArgs e)
        {
            IReadOnlyList<string> removed = Game_Manager.RemovedAdaptiveGames;
            if (removed.Count == 0)
            {
                BrowseForApp();
                return;
            }

            var menu = new ContextMenu { PlacementTarget = btnAddApp, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            AddMenuItem(LocalizationService.Get("Browse..."), BrowseForApp);
            menu.Items.Add(new Separator());
            foreach (string name in removed)
                AddMenuItem(LocalizationService.Format("Put back {0}", name), () => PutBackGame(name));
            menu.IsOpen = true;

            // A TextBlock header, because a plain string would lose the underscores in a name.
            void AddMenuItem(string label, Action action)
            {
                var item = new MenuItem { Header = new TextBlock { Text = label } };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
        }

        private void PutBackGame(string name)
        {
            AdaptiveRemovedGames.PutBack(name);
            ShowNewEntry(name);
        }

        /// <summary>
        /// Adds a game or app no launcher scan finds, from one dialog: pick its .exe, or open a
        /// folder and choose Open to add the folder (any .exe in it or a subfolder matches). It
        /// joins the list with a starting preset and is shown for editing.
        /// </summary>
        private void BrowseForApp()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = LocalizationService.Get("Pick the .exe, or open its folder and choose Open"),
                Filter = LocalizationService.Get("Programs (*.exe)|*.exe"),
                FileName = LocalizationService.Get("Use this folder"),
                CheckFileExists = false,
                ValidateNames = false,
            };
            if (dialog.ShowDialog() == true && AdaptiveCustomApps.Picked(dialog.FileName) is { } picked)
                AddApp(picked.Path, picked.IsFolder);
        }

        private void AddApp(string path, bool isFolder) => ShowNewEntry(Game_Manager.AddCustomApp(path, isFolder));

        /// <summary>Shows a game or app that just joined the list, with its earlier settings if it had any.</summary>
        private void ShowNewEntry(string name)
        {
            RebuildGamePicker();
            cbxPowerPreset.SelectedItem = name;
        }

        /// <summary>
        /// Takes the shown game or app off the list. Its preset stays, so adding it again brings
        /// its settings back.
        /// </summary>
        private void btnRemoveApp_Click(object sender, RoutedEventArgs e)
        {
            if (ShownGame is not { } name)
                return;

            Game_Manager.RemoveFromAdaptive(name);
            RebuildGamePicker();
        }

        private async void btnReloadApps_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // The button exists to pull in games installed since the last scan, so it
                // bypasses the debounce cap.
                await Game_Manager.RefreshGameLibraryAsync("Adaptive reload button", force: true);
                RebuildGamePicker();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to reload game apps");
            }
        }

        /// <summary>
        /// Rebuilds the game picker from the published list. The owner's selection is kept when
        /// that game survived the refresh, so a game installed mid-session appears without losing
        /// the preset being edited.
        /// </summary>
        private void RebuildGamePicker()
        {
            (List<string> items, int selectedIndex) = Game_Manager.BuildGamePickerItems(Game_Manager.AdaptiveGames, ShownGame);

            cbxPowerPreset.Items.Clear();
            foreach (string item in items)
                cbxPowerPreset.Items.Add(item);
            cbxPowerPreset.SelectedIndex = selectedIndex;
            mainCon.IsEnabled = ShownGame is not null;
            _gameWatcher.Rescan();
        }

        /// <summary>
        /// A page open is the signal that the list matters now, so refresh it then - capped,
        /// so navigating back and forth cannot re-walk every volume.
        /// </summary>
        private async Task RefreshGameLibraryOnOpenAsync()
        {
            try
            {
                if (await Game_Manager.RefreshGameLibraryAsync("Adaptive page shown") && IsLoaded)
                    RebuildGamePicker();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to refresh the game library");
            }
        }

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            if (ShownGame is not { } game)
                return;

            savePreset(game);
            _gameWatcher.Rescan(); // "Exclude from switching" may have changed
        }

        private void cbxBs2ProEnabled_Toggled(object sender, RoutedEventArgs e)
        {
            // Guard: don't allow enabling override when Flydigi is disabled in Settings
            if (!Settings.Default.EnableFlydigi)
            {
                cbxBs2ProEnabled.IsChecked = false;
                return;
            }

            bool enabled = cbxBs2ProEnabled.IsChecked ?? false;
            // Only the running game's cards take a device over
            if (!Live) return;

            // Route through DeviceApplier so subscribed pages get the event notification
            if (enabled)
            {
                _deviceApplier?.EnableFlydigiOverride();
                // Reset tracking so the next update() tick force-applies the profile to the device.
                lastBs2ProFanModeText = "";
                lastBs2ProRgbMode = "";
            }
            else
                _ = _deviceApplier!.DisableFlydigiOverrideAsync();
        }

        private void cbxWcEnabled_Toggled(object sender, RoutedEventArgs e)
        {
            // Prevent enabling if Hydro UI navigation is disabled in Settings.
            if ((cbxWcEnabled.IsChecked ?? false) && !Settings.Default.EnableHydroUiNavigation)
            {
                cbxWcEnabled.IsChecked = false;
                return;
            }

            // Prevent enabling if no watercooler is connected.
            if ((cbxWcEnabled.IsChecked ?? false) && !_hydroConnected)
            {
                cbxWcEnabled.IsChecked = false;
                return;
            }

            bool enabled = cbxWcEnabled.IsChecked ?? false;

            // Only the running game's cards take a device over
            if (!Live) return;

            // Route through DeviceApplier so subscribed pages get the event notification
            if (enabled)
            {
                _deviceApplier?.EnableWatercoolerOverride();
                // Reset tracking so the next update() tick force-applies the profile to the device.
                _lastWcCurve = CurveUnknown;
                lastWcRgbMode = RgbState.Off;
                lastWcRgbColor = RgbColor.Red;
            }
            else
                _ = _deviceApplier!.DisableWatercoolerOverrideAsync();
        }

        private async void cbxEcFanEnabled_Toggled(object sender, RoutedEventArgs e)
        {
            bool enabled = cbxEcFanEnabled.IsChecked ?? false;

            // Only the running game's cards take a device over
            if (!Live) return;

            if (enabled)
            {
                _deviceApplier?.EnableEcFanOverride();
                // Reset tracking so the next update() tick force-applies
                _lastFanCurve = CurveUnknown;
            }
            else
            {
                if (_deviceApplier is not null) await _deviceApplier.DisableEcFanOverrideAsync().ConfigureAwait(true);
            }
        }

        private RgbState lastWcRgbMode = RgbState.Off;
        private RgbColor lastWcRgbColor = RgbColor.Red;
        private string lastBs2ProFanModeText = "";
        private byte? lastBs2ProGear = 0;
        private ushort? lastBs2ProRpm = 0;
        private string lastBs2ProRgbMode = "";
        private byte lastBs2ProRgbR = 0;
        private byte lastBs2ProRgbG = 0;
        private byte lastBs2ProRgbB = 0;
        private byte lastBs2ProBrightness = 0;
        private string lastBs2ProSpeed = "Medium";
        // CPU/GPU tuning: the halves the editor edits for the shown game (copies of the saved
        // ones until Save), and what the tick last applied ("" for the running preset's own values).
        // The shown game's Air and Water halves, and the cards over them.
        private CoolingHalves _halves = new();
        private string? _lastTuningKey;

        // What of the game's tuning is in force: its half's parts, and its frequency window
        // on its own. Ending any of it applies the preset again, and what stays on goes back over it.
        private Models.TuningParts _tuningApplied;
        // KeyboardHidService for Light Bar control
        private KeyboardHidService? _hidService;
        private SemaphoreSlim _updateSemaphore = new(1, 1);
        private async void update()
        {
            // Prevent concurrent executions of adaptive_Tick
            if (!await _updateSemaphore.WaitAsync(TimeSpan.Zero))
                return;

            try
            {
                // Each step reads the controls, so it asks again whether they still show the
                // running game: the user may pick another while a step awaits its device.
                if (Live) await _presetSwitch.ConfigureAwait(true);
                if (Live) await ApplyWatercoolerIfNeeded();
                if (Live) await ApplyBs2ProIfNeeded();
                if (Live) await ApplyEcFanIfNeededAsync().ConfigureAwait(true);
                if (Live) ApplyKeyboardIfNeeded();
                if (Live) await ApplyTuningIfNeededAsync().ConfigureAwait(true);
                if (Live) ApplyLightBarIfNeeded();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed during adaptive mode update");
            }
            finally
            {
                _updateSemaphore.Release();
            }
        }

        #region Adaptive update helpers

        /// <summary>Water's cooling curve in Smart Mode, then the game's RGB, each once per change.</summary>
        private async Task ApplyWatercoolerIfNeeded()
        {
            if (!Settings.Default.EnableHydroUiNavigation || !_hydroConnected || !(cbxWcEnabled.IsChecked ?? false) || _deviceApplier is not { } devices)
                return;

            RunWcCurveIfChanged();

            // Smart Mode's temperature colours own the RGB while it runs.
            bool skipRgb = _hydroUIService?.IsSmartModeActive == true && _hydroUIService.GetSettings().SmartModeTemperatureRgb;
            RgbState curRgbMode = skipRgb ? lastWcRgbMode : GetRgbModeFromIndex(cbxWcRgbMode.SelectedIndex);
            RgbColor curRgbColor = skipRgb ? lastWcRgbColor : GetRgbColorFromIndex(cbxWcRgbColor.SelectedIndex);
            if (curRgbMode == lastWcRgbMode && curRgbColor == lastWcRgbColor)
                return;

            await devices.ApplyWatercoolerAsync(rgbMode: curRgbMode, rgbColor: curRgbColor);
            lastWcRgbMode = curRgbMode;
            lastWcRgbColor = curRgbColor;
        }

        private async Task ApplyBs2ProIfNeeded()
        {
            if (!Settings.Default.EnableFlydigi || !(cbxBs2ProEnabled.IsChecked ?? false))
                return;

            string bs2Mode = GetBs2ProFanModeFromIndex(cbxBs2ProFanMode.SelectedIndex);
            string bs2RgbMode = GetBs2ProRgbModeFromIndex(cbxBs2ProRgbMode.SelectedIndex);
            byte bs2R = (byte)(nudBs2ProRgbR.Value ?? 0);
            byte bs2G = (byte)(nudBs2ProRgbG.Value ?? 0);
            byte bs2B = (byte)(nudBs2ProRgbB.Value ?? 0);
            byte bs2Brightness = (byte)sliderBs2ProBrightness.Value;
            string bs2Speed = GetRgbSpeedNameFromSlider((int)sliderBs2ProRgbSpeed.Value);

            // --- Fan control (differs by mode) ---
            if (bs2Mode == "Curve")
            {
                await ApplyBs2ProCurveMode();
            }
            else
            {
                // For non-curve modes, stop smart control if active
                if (_bs2ProSmartControl != null)
                    StopBs2ProSmartControl();
                if (_bs1SmartControl != null)
                    StopFlydigiBs1SmartControl();

                byte? gear = null;
                ushort? rpm = null;
                if (bs2Mode == "Gear")
                    gear = (byte)(cbxBs2ProGear.SelectedIndex + 1);
                else if (bs2Mode == "Rpm")
                    rpm = (ushort)Math.Clamp((int)(nudBs2ProRpm.Value ?? 0), MinRpm,
                        (FlydigiHardwareDetector.ConnectedDeviceType == ConnectedDeviceType.BS1 ? MaxRpmBs1 : MaxRpmBs2));

                bool fanChanged = bs2Mode != lastBs2ProFanModeText ||
                    (bs2Mode == "Gear" && gear != lastBs2ProGear) ||
                    (bs2Mode == "Rpm" && rpm != lastBs2ProRpm);

                if (fanChanged)
                {
                    await _deviceApplier.ApplyFlydigiFanAsync(bs2Mode, gear, rpm);
                    lastBs2ProFanModeText = bs2Mode;
                    lastBs2ProGear = gear ?? lastBs2ProGear;
                    lastBs2ProRpm = rpm ?? lastBs2ProRpm;
                }
            }

            // --- RGB control (independent of fan mode) ---
            bool rgbChanged = bs2RgbMode != lastBs2ProRgbMode ||
                bs2R != lastBs2ProRgbR || bs2G != lastBs2ProRgbG ||
                bs2B != lastBs2ProRgbB || bs2Brightness != lastBs2ProBrightness ||
                bs2Speed != lastBs2ProSpeed;

            if (rgbChanged)
            {
                await _deviceApplier.ApplyFlydigiRgbAsync(bs2RgbMode, bs2R, bs2G, bs2B, bs2Brightness);

                // Fire preset-applied event so the Flydigi page can sync its UI.
                byte? fanGear = bs2Mode == "Gear" ? (byte?)(cbxBs2ProGear.SelectedIndex + 1) : null;
                ushort? fanRpm = bs2Mode == "Rpm"
                    ? (ushort?)Math.Clamp((int)(nudBs2ProRpm.Value ?? 0), MinRpm,
                        (FlydigiHardwareDetector.ConnectedDeviceType == ConnectedDeviceType.BS1 ? MaxRpmBs1 : MaxRpmBs2))
                    : null;
                _deviceApplier.RaiseFlydigiPresetApplied(bs2Mode, fanGear, fanRpm,
                    bs2RgbMode, bs2R, bs2G, bs2B, bs2Brightness);

                lastBs2ProRgbMode = bs2RgbMode;
                lastBs2ProRgbR = bs2R;
                lastBs2ProRgbG = bs2G;
                lastBs2ProRgbB = bs2B;
                lastBs2ProBrightness = bs2Brightness;
                lastBs2ProSpeed = bs2Speed;
            }
        }

        private async Task ApplyBs2ProCurveMode()
        {
            bool isBs1Curve = FlydigiHardwareDetector.ConnectedDeviceType == ConnectedDeviceType.BS1;

            if (isBs1Curve)
            {
                var bs1Service = App.GetService<FlydigiCoolerBleService>();
                if (bs1Service?.IsConnected != true)
                    return;

                FlydigiFanCurveProfile curveProfile = GetBs1CurveProfile(bs1Service);

                if (_bs1SmartControl == null)
                {
                    var tempProvider = new FlydigiTemperatureProvider();
                    _bs1SmartControl = new FlydigiBs1SmartControl(bs1Service, tempProvider);
                    _bs1SmartControl.ActiveProfile = curveProfile;
                    _bs1SmartControl.Settings = bs1Service.GetSettings();
                    _bs1SmartControl.TempSource = bs1Service.GetSettings().TempSource;
                    _bs1SmartControl.Start();
                }
                else
                {
                    _bs1SmartControl.ActiveProfile = curveProfile;
                }
            }
            else
            {
                var flydigiService = App.GetService<FlydigiCoolerHidService>();
                if (flydigiService?.IsConnected != true)
                    return;

                FlydigiFanCurveProfile curveProfile = GetBs2CurveProfile(flydigiService);

                if (_bs2ProSmartControl == null)
                {
                    _bs2ProTempProvider = new FlydigiTemperatureProvider();
                    _bs2ProSmartControl = new FlydigiSmartControl(flydigiService, _bs2ProTempProvider);
                    _bs2ProSmartControl.ActiveProfile = curveProfile;
                    _bs2ProSmartControl.Start();
                }
                else
                {
                    _bs2ProSmartControl.ActiveProfile = curveProfile;
                }
            }
        }

        private FlydigiFanCurveProfile GetBs1CurveProfile(FlydigiCoolerBleService bs1Service)
        {
            string curveProfileId = GetBs2ProCurveProfileId(cbxBs2ProCurve.SelectedIndex);
            return curveProfileId switch
            {
                CurveProfileSilent => FlydigiFanCurveProfile.CreateSilent(),
                CurveProfileQuiet => FlydigiFanCurveProfile.CreateQuiet(),
                CurveProfilePerformance => FlydigiFanCurveProfile.CreatePerformance(),
                CurveProfileFreezy => FlydigiFanCurveProfile.CreateFreezy(),
                CurveProfileCustom => LoadBs1CustomCurveProfile(bs1Service),
                _ => FlydigiFanCurveProfile.CreateBalanced()
            };
        }

        private FlydigiFanCurveProfile GetBs2CurveProfile(FlydigiCoolerHidService flydigiService)
        {
            string curveProfileId = GetBs2ProCurveProfileId(cbxBs2ProCurve.SelectedIndex);
            return curveProfileId switch
            {
                CurveProfileSilent => FlydigiFanCurveProfile.CreateSilent(),
                CurveProfileQuiet => FlydigiFanCurveProfile.CreateQuiet(),
                CurveProfilePerformance => FlydigiFanCurveProfile.CreatePerformance(),
                CurveProfileFreezy => FlydigiFanCurveProfile.CreateFreezy(),
                CurveProfileCustom => LoadCustomCurveProfile(flydigiService),
                _ => FlydigiFanCurveProfile.CreateBalanced()
            };
        }

        /// <summary>
        /// Applies the shown game's half for the cooling now over the running preset, only on a
        /// change: an edit, a switch, a cooler switch, the GPU tuner switching. Its CPU part and
        /// its GPU part each run while their switch is on and the part was edited; its frequency
        /// window runs while its switch is on. Something that stops running applies the preset
        /// again first; what is still on follows (<see cref="OnPresetApplied"/>).
        /// </summary>
        private async Task ApplyTuningIfNeededAsync()
        {
            Models.TuningParts wanted = (cbxCpuPowerEnabled.IsChecked == true ? Models.TuningParts.Cpu : 0)
                | (cbxGpuTuningEnabled.IsChecked == true ? Models.TuningParts.Gpu : 0);
            bool frequency = FrequencyOverrideOn;
            if (wanted == 0 && !frequency)
                return; // the switches gave back what they turned off

            Models.CoolingVariant variant = PresetProfiles.CurrentVariant;
            Models.CustomPreset half = _halves.For(variant);
            // A window never moved is still the game's: no floor, no cap.
            Models.TuningParts parts = (wanted & half.ChangedParts) | (frequency ? Models.TuningParts.Frequency : 0);
            string key = $"{variant}|{GpuTuner.IsExternal}|{parts}|{(parts != 0 ? System.Text.Json.JsonSerializer.Serialize(half) : "")}";
            if (key == _lastTuningKey)
                return;

            _lastTuningKey = key;
            if ((_tuningApplied & ~parts) != 0)
            {
                _tuningApplied = 0;
                if (_deviceApplier is not null)
                    await _deviceApplier.DisableCpuGpuOverrideAsync().ConfigureAwait(true);
                return;
            }

            if (parts == 0)
            {
                if (AdaptiveGame.TunesCpuGpu)
                    AdaptiveGame.SetTunesCpuGpu(false); // nothing of the game's runs
                return;
            }

            AdaptiveGame.SetTunesCpuGpu(true);
            await PresetProfileApplier.ApplyTuningAsync(half, $"Adaptive Mode ({AdaptiveGame.Current})", parts).ConfigureAwait(true);
            _tuningApplied = parts;
        }

        private bool FrequencyOverrideOn => cbxFrequencyEnabled.IsChecked == true && frequencyWindow.IsAvailable;

        #endregion

        private void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
                _ = RefreshGameLibraryOnOpenAsync();
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // Recheck Flydigi card visibility on navigation (device may have connected/disconnected)
            UpdateFlydigiCardVisibility();

            // Apply Smart Mode state on navigation
            bool smartModeActive = _hydroUIService?.IsSmartModeActive == true;
            if (smartModeActive)
            {
                spWcSmartModeBadge.Visibility = Visibility.Visible;
                bool tempRgb = _hydroUIService?.GetSettings().SmartModeTemperatureRgb == true;
                spWcRgb.Visibility = tempRgb ? Visibility.Collapsed : Visibility.Visible;
                tbWcSmartModeBadgeText.Text = LocalizationService.Get("Smart Mode ON");
            }
            else
            {
                spWcSmartModeBadge.Visibility = Visibility.Collapsed;
                spWcRgb.Visibility = Visibility.Visible;
            }

            // The CPU and GPU editors' cards, gates and slider limits follow Settings and the cooler.
            _ = RefreshTuningEditorsAsync();

            // Re-apply feature visibility gates so cards hide when Settings toggle is OFF
            ApplyFeatureVisibilityGates();

            UpdateAdpPresetModeLabel(Settings.Default.EnablePowerBoostMode);

            // Re-read the EC manual-control gate on navigation — a preset may have been
            // applied while this page was hidden, and the event only fires on change.
            _deviceApplier?.SyncManualControlLock();
            ApplyManualControlLockGates();

            // Update bottom bar boost mode label
            UpdateAdpPresetModeLabel(Settings.Default.EnablePowerBoostMode);

            // Defer preset loading to after the first frame renders so the page
            // appears immediately and control updates happen in a second pass.
            if (cbxPowerPreset.SelectedItem is string presetName)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    adaptivePresetManager = AdaptivePresetManager.OpenDefault(Settings.Default.Path);
                    // Don't reset tracking on navigation — just load the preset UI values
                    loadPreset(presetName, resetTracking: false);
                }, DispatcherPriority.Render);
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            // Save current UI values back to the active preset so that
            // unsaved changes (e.g., speed, brightness, color) persist
            // across navigation. Without this, Page_Loaded reloads the
            // preset from disk and overwrites in-flight edits.
            if (cbxPowerPreset.SelectedItem is string presetName && adaptivePresetManager != null)
            {
                try
                {
                    var existing = adaptivePresetManager.GetPreset(presetName);
                    if (existing != null)
                    {
                        // Patch only the keyboard RGB fields that can be edited
                        // without clicking Save Preset.
                        existing.Keyboard = keyboardEditor.Read();

                        adaptivePresetManager.SavePreset(presetName, existing);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Adaptive] Page_Unloaded save failed: {ex.Message}");
                }
            }
        }

        private static readonly TimeSpan GameExitGrace = TimeSpan.FromSeconds(10);

        private DateTime? _gameMissingSince;
        private bool _detecting;
        private bool _detectAgain;

        private bool AutoSwitchEnabled(GameLauncherItem item)
        {
            var preset = adaptivePresetManager.GetPreset(item.gameName);
            return preset?.isAutoSwitch ?? true;
        }

        private static bool IsGameWindow(WindowFacts window) =>
            AdaptiveGameDetector.IsGameWindow(AdaptiveGames, window);

        /// <summary>
        /// A game window opened, closed or took a game's title: look for the running game.
        /// Events arriving mid-detection run one more pass afterwards.
        /// </summary>
        private async void OnGameWindowsChanged(object? sender, EventArgs e)
        {
            if (_detecting)
            {
                _detectAgain = true;
                return;
            }

            _detecting = true;
            try
            {
                do
                {
                    _detectAgain = false;
                    await DetectRunningGameAsync();
                }
                while (_detectAgain);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to detect the running game");
            }
            finally
            {
                _detecting = false;
            }
        }

        private async Task DetectRunningGameAsync()
        {
            // After a crash, a game's tuning is a suspect like the preset's: not until the user
            // picks a preset again.
            if (!_gameWatcher.IsRunning || CrashRecovery.Active)
                return;

            IReadOnlyList<GameLauncherItem> games = AdaptiveGames;
            string? detected = await Task.Run(() => AdaptiveGameDetector.Detect(games, AutoSwitchEnabled));
            if (!_gameWatcher.IsRunning)
                return; // switched off meanwhile

            if (detected is null && ExitGraceLeft() is { } left)
                _gameWatcher.CheckAgainIn(left);
            else if (detected != AdaptiveGame.Current)
                await TuneForAsync(detected);
            else
                _gameMissingSince = null;

            await RefreshRunningAppsAsync();
        }

        /// <summary>
        /// A game that is gone keeps its settings for <see cref="GameExitGrace"/>, as a launcher
        /// may be restarting it. Null once that is over, or with no game to miss.
        /// </summary>
        private TimeSpan? ExitGraceLeft()
        {
            if (AdaptiveGame.Current is null)
                return null;

            DateTime now = DateTime.UtcNow;
            _gameMissingSince ??= now;
            TimeSpan left = GameExitGrace - (now - _gameMissingSince.Value);
            return left > TimeSpan.Zero ? left : null;
        }

        #region Watercooler Helpers

        /// <summary>
        /// Handles watercooler connection/disconnection events at runtime.
        /// Shows or hides the Hydro UI card and disables the checkbox when disconnected.
        /// </summary>
        private void OnWaterCoolerConnectionStateChanged(object? sender, HydroUIService.WatercoolerConnectionState state)
        {
            Dispatcher.Invoke(() =>
            {
                bool wasConnected = _hydroConnected;
                _hydroConnected = state == HydroUIService.WatercoolerConnectionState.Connected;

                if (_hydroConnected && !wasConnected)
                {
                    // Cooler just connected — show the card (respecting Settings gate).
                    sdHydroUI.Visibility = Visibility.Visible;
                    ApplyFeatureVisibilityGates();

                    // Its switch stays off without a cooler; a game that wants it gets it now.
                    if (Live && adaptivePresetManager.GetPreset(ShownGame!)?.WcEnabled == true)
                        cbxWcEnabled.IsChecked = true;
                }
                else if (!_hydroConnected && wasConnected)
                {
                    // Cooler just disconnected — hide card, disable checkbox, stop override.
                    sdHydroUI.Visibility = Visibility.Collapsed;
                    cbxWcEnabled.IsChecked = false;

                    if (_deviceApplier?.IsWatercoolerOverridden == true)
                        _ = _deviceApplier.DisableWatercoolerOverrideAsync();
                }
            });
        }

        private void OnSmartModeStateChanged(object? sender, bool isActive)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                if (isActive)
                {
                    spWcSmartModeBadge.Visibility = Visibility.Visible;
                    tbWcSmartModeBadgeText.Text = LocalizationService.Get("Smart Mode ON");

                    // Hide RGB controls when Smart Mode temperature-based RGB is active
                    bool tempRgb = _hydroUIService?.GetSettings().SmartModeTemperatureRgb == true;
                    spWcRgb.Visibility = tempRgb ? Visibility.Collapsed : Visibility.Visible;
                }
                else
                {
                    spWcSmartModeBadge.Visibility = Visibility.Collapsed;
                    spWcRgb.Visibility = Visibility.Visible;
                }
            });
        }

        private static RgbState GetRgbModeFromIndex(int index)
        {
            return (index + 1) switch
            {
                1 => RgbState.Off,
                2 => RgbState.Static,
                3 => RgbState.Breathe,
                4 => RgbState.Colorful,
                _ => RgbState.BreatheColor
            };
        }

        private static int GetRgbModeIndex(RgbState mode)
        {
            return mode switch
            {
                RgbState.Off => 0,
                RgbState.Static => 1,
                RgbState.Breathe => 2,
                RgbState.Colorful => 3,
                RgbState.BreatheColor => 4,
                _ => 0
            };
        }

        private static RgbColor GetRgbColorFromIndex(int index)
        {
            return (index + 1) switch
            {
                1 => RgbColor.Red,
                2 => RgbColor.Green,
                3 => RgbColor.Blue,
                _ => RgbColor.White
            };
        }

        private static int GetRgbColorIndex(RgbColor color)
        {
            return color switch
            {
                RgbColor.Red => 0,
                RgbColor.Green => 1,
                RgbColor.Blue => 2,
                RgbColor.White => 3,
                _ => 0
            };
        }

        private void cbxWcRgbMode_SelectionChanged(object sender, RoutedEventArgs e)
        {
            if (spWcRgbColor == null) return;

            var mode = GetRgbModeFromIndex(cbxWcRgbMode.SelectedIndex);
            var visibility = mode switch
            {
                RgbState.Static or RgbState.Breathe => Visibility.Visible,
                _ => Visibility.Collapsed
            };
            spWcRgbColor.Visibility = visibility;
            WcRgbColorDivider.Visibility = visibility;
        }

        #endregion

        #region BS2 Pro Helpers

        private static string GetBs2ProFanModeFromIndex(int index)
        {
            return (index + 1) switch
            {
                1 => FanModeGear,
                2 => FanModeRpm,
                _ => FanModeCurve
            };
        }

        private static int GetBs2ProFanModeIndex(string mode)
        {
            return mode switch
            {
                FanModeGear => 0,
                FanModeRpm => 1,
                FanModeCurve => 2,
                _ => 0
            };
        }

        private static string GetBs2ProCurveProfileId(int index)
        {
            return index switch
            {
                0 => CurveProfileSilent,
                1 => CurveProfileQuiet,
                2 => CurveProfileBalanced,
                3 => CurveProfilePerformance,
                4 => CurveProfileFreezy,
                5 => CurveProfileCustom,
                _ => CurveProfileSilent
            };
        }

        private static int GetBs2ProCurveIndex(string profileId)
        {
            return profileId switch
            {
                CurveProfileSilent => 0,
                CurveProfileQuiet => 1,
                CurveProfileBalanced => 2,
                CurveProfilePerformance => 3,
                CurveProfileFreezy => 4,
                CurveProfileCustom => 5,
                _ => 0
            };
        }

        /// <summary>Stops and disposes the BS2 Pro smart control (curve mode) if active.</summary>
        private void StopBs2ProSmartControl()
        {
            if (_bs2ProSmartControl != null)
            {
                try { _bs2ProSmartControl.Stop(); } catch (Exception) { /* ignore */ }
                try { _bs2ProSmartControl.Dispose(); } catch (Exception) { /* ignore */ }
                _bs2ProSmartControl = null;
            }
            if (_bs2ProTempProvider != null)
            {
                try { _bs2ProTempProvider.Dispose(); } catch (Exception) { /* ignore */ }
                _bs2ProTempProvider = null;
            }
        }

        private void StopFlydigiBs1SmartControl()
        {
            if (_bs1SmartControl != null)
            {
                try { _bs1SmartControl.Stop(); } catch (Exception) { /* ignore */ }
                try { _bs1SmartControl.Dispose(); } catch (Exception) { /* ignore */ }
                _bs1SmartControl = null;
            }
        }

        /// <summary>Loads the custom curve profile from Bs1 settings, falling back to Balanced.</summary>
        private static FlydigiFanCurveProfile LoadBs1CustomCurveProfile(FlydigiCoolerBleService bs1Service)
        {
            try
            {
                var bs1Settings = bs1Service.GetSettings();
                if (!string.IsNullOrEmpty(bs1Settings.CustomCurveJson))
                {
                    return FlydigiFanCurveProfile.FromJSON(bs1Settings.CustomCurveJson);
                }
            }
            catch (Exception)
            {
                // Corrupted custom curve JSON — fall back to Balanced
            }
            return FlydigiFanCurveProfile.CreateBalanced();
        }

        /// <summary>Loads the custom curve profile from Bs2Pro settings, falling back to Balanced.</summary>
        private static FlydigiFanCurveProfile LoadCustomCurveProfile(FlydigiCoolerHidService? flydigiService)
        {
            try
            {
                if (flydigiService == null)
                    return FlydigiFanCurveProfile.CreateBalanced();
                var bs2Settings = flydigiService.GetSettings();
                if (!string.IsNullOrEmpty(bs2Settings.CustomCurveJson))
                {
                    return FlydigiFanCurveProfile.FromJSON(bs2Settings.CustomCurveJson);
                }
            }
            catch (Exception)
            {
                // Corrupted custom curve JSON — fall back to Balanced
            }
            return FlydigiFanCurveProfile.CreateBalanced();
        }

        private void cbxBs2ProFanMode_SelectionChanged(object sender, EventArgs e)
        {
            UpdateBs2ProModeUI();
        }

        private void UpdateBs2ProModeUI()
        {
            // Guard for the SelectionChanged the fan-mode ComboBox raises while the page is
            // still being built, before the controls declared below it exist.
            if (spBs2ProGear == null)
                return;

            var mode = cbxBs2ProFanMode.SelectedIndex;
            spBs2ProGear.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
            spBs2ProRpm.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
            spBs2ProCurve.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;

            // Hide curve editor when leaving Curve (Auto) mode — it only makes sense
            // inside the Curve mode sub-pane. Re-show if already in Curve + Custom.
            if (mode != 2)
            {
                Bs2ProCurveEditor.Visibility = Visibility.Collapsed;
            }
            else if (Bs2ProCurveEditor is not null && cbxBs2ProCurve?.SelectedIndex == 5)
            {
                // Re-entering Curve mode with Custom selected — re-show editor
                Bs2ProCurveEditor.Visibility = Visibility.Visible;
                try
                {
                    var flydigiService = App.GetService<FlydigiCoolerHidService>();
                    Bs2ProCurveEditor.SetCurve(LoadCustomCurveProfile(flydigiService));
                }
                catch (Exception)
                {
                    Bs2ProCurveEditor.SetCurve(FlydigiFanCurveProfile.CreateBalanced());
                }
            }

            SyncBs2ProDividers();
        }

        private void cbxBs2ProCurve_SelectionChanged(object sender, EventArgs e)
        {
            // Guard for the SelectionChanged raised while the page is still being built.
            if (cbxBs2ProCurve is null || Bs2ProCurveEditor is null)
                return;

            bool isCustom = cbxBs2ProCurve.SelectedIndex == 5;
            Bs2ProCurveEditor.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
            SyncBs2ProDividers();

            if (isCustom)
            {
                // Load custom curve or fall back to Balanced default
                try
                {
                    var flydigiService = App.GetService<FlydigiCoolerHidService>();
                    Bs2ProCurveEditor.SetCurve(LoadCustomCurveProfile(flydigiService));
                }
                catch (Exception)
                {
                    Bs2ProCurveEditor.SetCurve(FlydigiFanCurveProfile.CreateBalanced());
                }
            }
        }

        // RGB helpers

        private static string GetBs2ProRgbModeFromIndex(int index)
        {
            return (index + 1) switch
            {
                1 => RgbModeOff,
                2 => RgbModeSmartTemp,
                3 => RgbModeStatic,
                4 => RgbModeBreathing,
                5 => RgbModeFlowing,
                _ => RgbModeStatic
            };
        }

        private static int GetBs2ProRgbModeIndex(string mode)
        {
            return mode switch
            {
                RgbModeOff => 0,
                RgbModeSmartTemp => 1,
                RgbModeStatic => 2,
                RgbModeBreathing => 3,
                RgbModeFlowing => 4,
                _ => 2
            };
        }

        private void cbxBs2ProRgbMode_SelectionChanged(object sender, EventArgs e)
        {
            UpdateBs2ProRgbUI();
        }

        private void UpdateBs2ProRgbUI()
        {
            // Guard for the SelectionChanged raised while the page is still being built,
            // before the RGB sub-rows exist.
            if (spBs2ProRgbOff is null)
                return;

            // BS1 has no RGB: its mode row is collapsed, and no sub-row may appear under it.
            if (spBs2ProRgbMode.Visibility != Visibility.Visible)
            {
                HideAllBs2ProRgbControls();
                SyncBs2ProDividers();
                return;
            }

            // Hide all first, then show what's needed for the selected mode
            HideAllBs2ProRgbControls();

            var mode = cbxBs2ProRgbMode.SelectedIndex;

            switch (mode)
            {
                case 0: // Off
                    spBs2ProRgbOff.Visibility = Visibility.Visible;
                    break;
                case 1: // Smart-Temp — the device animates on its own, nothing to configure
                    break;
                case 2: // Static
                    spBs2ProRgbColorPicker.Visibility = Visibility.Visible;
                    spBs2ProRgbBrightness.Visibility = Visibility.Visible;
                    break;
                case 3: // Breathing
                    spBs2ProRgbColorPicker.Visibility = Visibility.Visible;
                    spBs2ProRgbBrightness.Visibility = Visibility.Visible;
                    break;
                case 4: // Flowing — no color picker, brightness and speed only
                    spBs2ProRgbBrightness.Visibility = Visibility.Visible;
                    spBs2ProRgbSpeed.Visibility = Visibility.Visible;
                    break;
            }

            SyncBs2ProDividers();
        }

          /* ------------------------------------------------------------------ */
        /*  Bs2Pro: slider value text sync + color picker                     */
        /* ------------------------------------------------------------------ */

        private void Bs2ProRpmSlider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Bs2ProRpmValueText is null || nudBs2ProRpm is null)
                return;
            Bs2ProRpmValueText.Text = ((int)sdBs2ProRpm.Value).ToString();
            nudBs2ProRpm.Value = sdBs2ProRpm.Value;
        }

        private void Bs2ProBrightnessSlider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Bs2ProRgbBrightnessValueText is null)
                return;
            Bs2ProRgbBrightnessValueText.Text = ((int)sliderBs2ProBrightness.Value).ToString();
        }

        private void Bs2ProRgbSpeedSlider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Bs2ProRgbSpeedValueText is null)
                return;
            Bs2ProRgbSpeedValueText.Text = GetRgbSpeedNameFromSlider((int)sliderBs2ProRgbSpeed.Value);
        }

        private void Bs2ProRgbColorPicker_ColorChangedDelayed(object? sender, EventArgs e)
        {
            var color = Bs2ProRgbColorPicker.SelectedColor;
            nudBs2ProRgbR.Value = color.R;
            nudBs2ProRgbG.Value = color.G;
            nudBs2ProRgbB.Value = color.B;
        }

        /* ------------------------------------------------------------------ */
        /*  Bs2Pro: speed name mapping (same as Flydigi page)                  */
        /* ------------------------------------------------------------------ */

        private static string GetRgbSpeedNameFromSlider(int value) => value switch
        {
            0 => "Slow",
            1 => "Medium",
            2 => "Fast",
            _ => "Medium"
        };

        private static int GetRgbSpeedIndex(string? name) => name?.ToLowerInvariant() switch
        {
            "slow" => 0,
            "medium" => 1,
            "fast" => 2,
            _ => 1
        };

        #endregion

        #region CPU / GPU event handlers

        /// <summary>
        /// The CPU Power, Frequency and GPU switches. The next tick applies what is on; with
        /// all off, the running preset is applied again, whole.
        /// </summary>
        private void TuningOverride_Toggled(object sender, RoutedEventArgs e)
        {
            if (!Live)
                return;

            _lastTuningKey = null;
            bool anyOn = cbxCpuPowerEnabled.IsChecked == true || cbxGpuTuningEnabled.IsChecked == true || cbxFrequencyEnabled.IsChecked == true;
            if (!anyOn && AdaptiveGame.TunesCpuGpu)
            {
                _tuningApplied = default;
                AdaptiveGame.SetTunesCpuGpu(false);
                _ = _deviceApplier?.DisableCpuGpuOverrideAsync();
            }
        }

        /// <summary>An edit reaches the shown half at once, so the next tick applies it.</summary>
        private void tuningEditor_Edited(object? sender, EventArgs e) => ((PresetTuningEditor)sender!).WriteShownHalf();

        /// <summary>Both editors look at the machine; the GPU card shows only with an NVIDIA GPU.</summary>
        private async Task RefreshTuningEditorsAsync()
        {
            await Task.WhenAll(cpuTuningEditor.RefreshAsync(), gpuTuningEditor.RefreshAsync()).ConfigureAwait(true);
            sdGpu.Visibility = gpuTuningEditor.HasNvidia ? Visibility.Visible : Visibility.Collapsed;
        }

        #endregion

        #region Per-game profile helpers (gaps)

        /// <summary>Gap 3: Serializes the current Flydigi custom curve points to JSON for per-game save.</summary>
        private string GetBs2ProCurvePointsJson()
        {
            try
            {
                // Only save custom curve points when Custom is selected
                if (GetBs2ProCurveProfileId(cbxBs2ProCurve.SelectedIndex) != CurveProfileCustom)
                    return string.Empty;

                if (Bs2ProCurveEditor is not null)
                {
                    var curve = Bs2ProCurveEditor.GetCurve();
                    return curve.ToJSON();
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to get Flydigi custom curve points");
            }
            return string.Empty;
        }

        /// <summary>Gap 3: Restores Flydigi custom curve points from per-game profile into the editor.</summary>
        private void ApplyBs2ProCurvePoints(string curvePointsJson)
        {
            try
            {
                if (string.IsNullOrEmpty(curvePointsJson))
                    return;

                var profile = FlydigiFanCurveProfile.FromJSON(curvePointsJson);
                if (Bs2ProCurveEditor is not null)
                    Bs2ProCurveEditor.SetCurve(profile);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to apply Flydigi custom curve points from preset");
            }
        }

     #endregion

        /// <summary>
        /// Resets all diff-tracking variables so the next update() tick will
        /// force-apply everything. Call after system resume from sleep/hibernation
        /// because the hardware reverts to BIOS defaults while our cached values
        /// still believe they're applied.
        /// </summary>
        public void InvalidateAllLastValues()
        {
            _lastTuningKey = null;
            // Reset watercooler last values
            lastWcRgbMode = RgbState.Off;
            lastWcRgbColor = RgbColor.Red;
            // Reset BS2 Pro last values
            lastBs2ProFanModeText = string.Empty;
            lastBs2ProGear = null;
            lastBs2ProRpm = null;
            lastBs2ProRgbMode = string.Empty;
            lastBs2ProRgbR = 0;
            lastBs2ProRgbG = 0;
            lastBs2ProRgbB = 0;
            lastBs2ProBrightness = 0;
            lastBs2ProSpeed = "Medium";
            ResetLightingTracking();
            ResetCurveTracking();
        }

    }
}
