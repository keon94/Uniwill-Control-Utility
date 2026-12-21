using Microsoft.Extensions.Logging;
using Serilog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Scripts.GPUs.NVIDIA;
using Uniwill_Control_Utility.Scripts.Intel_Backend;
using Uniwill_Control_Utility.Scripts.Misc;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;
using UCU.Core.Supervision;
using Wpf.Ui.Abstractions.Controls;
namespace Uniwill_Control_Utility.Views.Pages
{
    public partial class Presets : INavigationAware
    {
        private readonly ILogger<Presets> _logger;
        private readonly DeviceApplier? _deviceApplier;
        private readonly PresetsNavigationRequest _navigationRequest;
        // The preset shown on the page (a category's Default or one of its profiles; it differs
        // from the running one until Apply). Which cooling half of a profile is edited is the
        // tuning editor's ShownVariant.
        private PresetSelection _selected = new(PresetCategory.Gaming, null);

        private bool IsEditingProfile => _selected.Profile is not null;

        // The editor holds edits not yet written to the shown profile, and an Apply is running:
        // together with what the last apply wrote, they decide whether Save and Apply are lit.
        private bool _editorDirty;
        private bool _applying;

        // Diagnostic logging (visible in Serilog log file)
        private static void DebugLog(string message)
        {
            try { Log.Information("[Presets] {Message}", message); } catch { }
        }

        // Adaptive Mode override snackbar
        private Wpf.Ui.Controls.Snackbar? _adaptiveSnackbar;

        // Voltage control (Curve Optimizer) is AMD-only and gated by the EnableCpuVoltageControl setting.
        // Intel scenarios have no voltage control at all — the undervolt UI and MSR commands are removed.
        private bool CpuVoltageEnabled => Settings.Default.EnableCpuVoltageControl;

        public Presets(
            ILogger<Presets> logger,
            PresetsNavigationRequest navigationRequest,
            DeviceApplier? deviceApplier = null,
            QKeyButtonService? qKeyButton = null)
        {
            _logger = logger;
            _navigationRequest = navigationRequest;
            _deviceApplier = deviceApplier;
            // Lets a preset applied by the physical button drive this page's selection state.
            qKeyButton?.RegisterPresetsPage(this);
            InitializeComponent();
            _ = Tablet.TabletDevices;
        }

        public async Task OnNavigatedToAsync()
        {
            try
            {
                // Subscribe to DiagnosticLogger events so deep code (EC, NVML) posts to our UI log
                DiagnosticLogger.OnMessage += DiagnosticLogger_OnMessage;
                GpuTuner.Changed += OnGpuTunerChanged;
                PresetProfileApplier.Applied += OnPresetApplied;
            AdaptiveGame.Changed += OnAdaptiveGameChanged;

                // The tuning cards: which ones this machine shows, the GPU power gate, and the
                // sliders' limits. The status card's rows follow the same platform.
                await tuningEditor.RefreshAsync().ConfigureAwait(true);
                _hasNvidia = tuningEditor.HasNvidia;
                applyStatusPlatform();
                applyStatusGpuRows();
                setProfileTooltips();
                loadSavedProfile();

                // A shown profile's values were loaded by loadSavedProfile above; refresh
                // the status here because Page_Loaded only fires once for scoped pages
                // that stay in the visual tree.
                if (IsEditingProfile)
                {
                    updateStatus();

                    // Force a visual refresh on cached pages. WPF doesn't re-render
                    // TextBlock elements when .Text is set programmatically on a
                    // page that was previously displayed with different values.
                    // Defer a second pass to the next dispatcher cycle so the visual
                    // tree has processed the initial changes.
                    _ = this.Dispatcher.InvokeAsync(() =>
                    {
                        updateStatus();
                        this.UpdateLayout();
                    }, DispatcherPriority.Background);
                }

                // Refresh preset mode label and bottom bar stroke on every navigation
                // (handles settings changes from the Settings page).
                UpdatePresetModeLabel(Settings.Default.EnablePowerBoostMode);

                // Update overlay based on Adaptive Mode override state
                UpdateAdaptiveOverlay();

                OpenRequestedTuningSection();

                // The GPU power-ceiling card reads the driver key through the engine,
                // so its state is re-read on every navigation (the Settings page owns
                // the Power boost mode toggle this card gates on). Not awaited: the
                // page must not wait on the engine to finish painting.
                _ = RefreshRomOverrideAsync();
            }
            catch (Exception ex)
            {
                // Broad catch: OnNavigatedToAsync can fail from any UI control
                // initialization issue (missing resources, null controls, etc.).
                _logger.LogError(ex, "Failed to navigate to Presets page");
            }
        }

        private void OpenRequestedTuningSection()
        {
            if (!_navigationRequest.TryConsume(out PresetsTuningSection section))
                return;

            // Tuning controls live in a profile's editor: show the first profile of the
            // shown category when its Default is up (a Default has no editor).
            if (!IsEditingProfile && PresetProfiles.Catalog.In(_selected.Category).Skip(1).FirstOrDefault() is { } firstProfile)
                ShowPreset(firstProfile);

            tuningEditor.Reveal(section);
        }

        public Task OnNavigatedFromAsync()
        {
            DiagnosticLogger.OnMessage -= DiagnosticLogger_OnMessage;
            GpuTuner.Changed -= OnGpuTunerChanged;
            PresetProfileApplier.Applied -= OnPresetApplied;
            AdaptiveGame.Changed -= OnAdaptiveGameChanged;
            return Task.CompletedTask;
        }

        private void DiagnosticLogger_OnMessage(string line)
        {
            // Only show messages from files relevant to GPU power control debugging.
            // Filters out Adaptive game-detection spam, fan polling, etc.
            if (line.Contains("[RyzenAdj_To_UCU.") ||
                line.Contains("[NvTuning.") ||
                line.Contains("[EcEngine.") ||
                line.Contains("[Presets.") ||
                line.Contains("[Translate") ||
                line.Contains("[WinPower]") ||
                line.Contains("[VfCurveEditor.") ||
                line.Contains("SMU ") ||
                line.Contains("[PresetProfileApplier]"))
            {
                DebugLog(line);
            }
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // Read back GPU clock offsets from hardware (Afterburner, NVCP, etc.)
            // A shown profile keeps its saved offsets unless both are zero.
            tuningEditor.ReadBackGpuClockOffsets();

            updateStatus();

            // Update overlay based on Adaptive Mode override state
            UpdateAdaptiveOverlay();
        }

        /// <summary>
        /// Shows/hides the adaptive override overlay and snackbar on the Presets page.
        /// Only while a running game's preset or CPU/GPU tuning replaces the user's preset.
        /// </summary>
        private void UpdateAdaptiveOverlay()
        {
            if (AdaptiveGame.ReplacesPreset)
            {
                overlayAdaptiveWarning.Visibility = Visibility.Visible;
                ShowAdaptiveSnackbar();
            }
            else
            {
                overlayAdaptiveWarning.Visibility = Visibility.Collapsed;
                HideAdaptiveSnackbar();
            }
        }

        /// <summary>A game may start or end while this page is open.</summary>
        private void OnAdaptiveGameChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(() =>
            {
                if (AdaptiveGame.ReplacesPreset != (overlayAdaptiveWarning.Visibility == Visibility.Visible))
                    UpdateAdaptiveOverlay();
            });

        private void ShowAdaptiveSnackbar()
        {
            if (_adaptiveSnackbar != null)
                SnackbarPresenter.HideCurrent();

            _adaptiveSnackbar = new Wpf.Ui.Controls.Snackbar(SnackbarPresenter)
            {
                Title = "Adaptive Mode Override",
                Content = "Adaptive Mode is currently controlling CPU/GPU tuning. Controls on this page are currently disabled.",
                Appearance = Wpf.Ui.Controls.ControlAppearance.Info,
                Icon = new Wpf.Ui.Controls.FontIcon { FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons"), Glyph = "", FontSize = 16, Margin = new System.Windows.Thickness(0, 0, 10, 0) },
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
        /// Shows a short-lived snackbar above the bottom bar for save/clear actions.
        /// Primary-styled, no close button, 3 second timeout.
        /// </summary>
        private void ShowPresetSnackbar(string title, string message)
        {
            SnackbarPresenter.HideCurrent();

            var snackbar = new Wpf.Ui.Controls.Snackbar(SnackbarPresenter)
            {
                Title = title,
                Content = message,
                Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
                IsCloseButtonEnabled = false,
                Timeout = TimeSpan.FromSeconds(3)
            };

            if (SnackbarPresenter.IsLoaded)
                snackbar.Show(true);
            else
                SnackbarPresenter.Loaded += (s, e) => snackbar.Show(true);
        }

        /// <summary>The user edited a value in the tuning cards: the status card follows.</summary>
        private void tuningEditor_Edited(object? sender, EventArgs e)
        {
            _editorDirty = true;
            updateStatus();
            RefreshPendingActions();
        }

        /// <summary>
        /// The V-F curve editor stored a curve in the profile half it was opened on (even if the
        /// page has moved on since): store the profiles.
        /// </summary>
        private void tuningEditor_VfCurveSaved(object? sender, EventArgs e)
        {
            PresetProfiles.Save(PresetProfiles.Catalog.Profiles);
            RefreshPendingActions();
        }

        /// <summary>A preset was applied, from here or elsewhere (tray, automations, the button).</summary>
        private void OnPresetApplied(object? sender, EventArgs e) =>
            Dispatcher.InvokeAsync(RefreshPendingActions);

        /// <summary>
        /// Undo, Save and Apply are lit only while they have something to do. Undo and Save: the
        /// editor holds edits the profile does not. Apply: the shown preset is not what the last
        /// apply wrote, or the editor holds edits to the half that applies now.
        /// </summary>
        private void RefreshPendingActions()
        {
            bool editsApplyNow = _editorDirty && tuningEditor.ShownVariant == PresetProfiles.CurrentVariant;
            bool notRunning = PresetProfileApplier.StampOf(_selected) != PresetProfileApplier.LastAppliedStamp;
            btnApply.IsEnabled = !_applying && (editsApplyNow || notRunning);
            btnSave.IsEnabled = _editorDirty;
            btnUndo.IsEnabled = _editorDirty;
        }

        /// <summary>
        /// The status card's rows for this machine: Intel names its limits PL1/PL2 and has no
        /// TjMax, and the CO row exists only where voltage control does (AMD, setting on).
        /// </summary>
        private void applyStatusPlatform()
        {
            if (Family.TYPE == Family.ProcessorType.Intel)
            {
                // Status card: switch labels to Intel-appropriate names
                tbPl1Label.Text = "PL1";
                tbPl2Label.Text = "PL2";
                tbTjMaxLabel.Visibility = Visibility.Collapsed;
                tbTjMax.Visibility = Visibility.Collapsed;
            }

            bool voltageEnabled = CpuVoltageEnabled && Family.TYPE != Family.ProcessorType.Intel;
            tbCoLabel.Visibility = voltageEnabled ? Visibility.Visible : Visibility.Collapsed;
            tbCoOffset.Visibility = voltageEnabled ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// The status card's GPU rows: the clock offsets only while UCU tunes the clocks
        /// (App-based), Dynamic Boost only with Power boost mode off.
        /// </summary>
        private void applyStatusGpuRows()
        {
            bool gpuClockEnabled = GpuTuner.OwnsClocks;
            tbCoreLabel.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;
            tbCoreClock.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;
            tbMemLabel.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;
            tbMemClock.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;

            bool dbVisible = !Settings.Default.EnablePowerBoostMode;
            tbDbLabel.Visibility = dbVisible ? Visibility.Visible : Visibility.Collapsed;
            tbGpuDb.Visibility = dbVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// The option moved (here or in Settings): the status and the unlock follow; the
        /// tuning card follows on its own.
        /// </summary>
        private void OnGpuTunerChanged(object? sender, EventArgs e) => Dispatcher.Invoke(() =>
        {
            applyStatusGpuRows();
            updateStatus();
            _ = RefreshRomOverrideAsync();
        });

        /// <summary>
        /// Updates the preset mode label in the bottom bar and the boost accent stroke.
        /// Shows "Boost" when Power boost mode is ON, hides the label otherwise.
        /// Also shows/hides the bottom bar accent stroke.
        /// </summary>
        private void UpdatePresetModeLabel(bool boostEnabled)
        {
            if (lblPresetMode != null)
            {
                lblPresetMode.Text = boostEnabled ? "Power Boost ON" : "";
                lblPresetMode.Visibility = boostEnabled ? Visibility.Visible : Visibility.Collapsed;
            }

            // Show/hide bottom bar accent stroke
            if (bottomBar != null)
            {
                if (boostEnabled)
                {
                    bottomBar.BorderBrush = (System.Windows.Media.Brush)FindResource("AccentFillColorDefaultBrush");
                    bottomBar.BorderThickness = new Thickness(0, 0, 0, 2);
                }
                else
                {
                    bottomBar.BorderBrush = null;
                    bottomBar.BorderThickness = new Thickness(0);
                }
            }
        }

        private void setProfileTooltips()
        {
            bool hydro = tuningEditor.ShowsWaterCooling;
            string coolingLabel = hydro ? " (water)" : " (air)";
            var limits = tuningEditor.GetPowerLimits();
            bool gpuBoostEnabled = Settings.Default.EnablePowerBoostMode;

            // Try to get SKU-specific profile data for tooltips
            Models.SkuProfileEntry? officeProfile = Services.SkuResolver.GetProfile("office");
            Models.SkuProfileEntry? gamingProfile = Services.SkuResolver.GetProfile("gaming");
            Models.SkuProfileEntry? turboProfile = Services.SkuResolver.GetProfile("turbo");

            // Build GPU tooltip text — hide Dynamic Boost mention entirely when Power boost mode is ON
            static string GpuTooltip(Models.SkuProfileEntry? profile, bool boostEnabled)
            {
                if (profile == null)
                    return "TGP: 150W";

                int tgp = profile.GpuTgp;
                bool db = profile.DynamicBoost;
                int dbOffset = profile.DynamicBoostOffset;

                if (boostEnabled)
                {
                    // Merge TGP + DB into pure TGP, no DB mention
                    if (db)
                        tgp += dbOffset;
                    return $"TGP: {tgp}W";
                }

                return db
                    ? $"TGP: {tgp}W | Dynamic Boost: On (+{dbOffset}W)"
                    : $"TGP: {tgp}W | Dynamic Boost: Off";
            }

            if (Family.TYPE == Family.ProcessorType.Amd_Apu)
            {
                int cpuMax = limits?.CpuPl1Sustained ?? 135;

                string officeCpu = officeProfile != null
                    ? $"Sustained: {officeProfile.CpuPl1}W | Boost: {officeProfile.CpuPl2}W"
                    : "Sustained: 45W | Boost: 45W";
                string officeGpu = GpuTooltip(officeProfile, gpuBoostEnabled);

                string gamingCpu = gamingProfile != null
                    ? $"Sustained: {gamingProfile.CpuPl1}W | Boost: {gamingProfile.CpuPl2}W"
                    : "Sustained: 75W | Boost: 85W";
                string gamingGpu = GpuTooltip(gamingProfile, gpuBoostEnabled);

                string turboGpu = GpuTooltip(turboProfile, gpuBoostEnabled);

                btnOffice.ToolTip = CreateTooltip("Office", "CPU Power Limits", officeCpu, "GPU Power Limits", officeGpu);
                btnGaming.ToolTip = CreateTooltip("Gaming", "CPU Power Limits", gamingCpu, "GPU Power Limits", gamingGpu);
                btnTurbo.ToolTip = CreateTooltip("Turbo",
                    "CPU Power Limits", $"Sustained: {cpuMax}W | Boost: {cpuMax}W{coolingLabel}",
                    "GPU Power Limits", turboGpu);
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                string officeCpu = officeProfile != null
                    ? $"PL1: {officeProfile.CpuPl1}W | PL2: {officeProfile.CpuPl2}W"
                    : "PL1: 25W | PL2: 35W";
                string officeGpu = GpuTooltip(officeProfile, gpuBoostEnabled);

                string gamingCpu = gamingProfile != null
                    ? $"PL1: {gamingProfile.CpuPl1}W | PL2: {gamingProfile.CpuPl2}W"
                    : "PL1: 45W | PL2: 60W";
                string gamingGpu = GpuTooltip(gamingProfile, gpuBoostEnabled);

                string turboCpu = turboProfile != null
                    ? $"PL1: {turboProfile.CpuPl1}W | PL2: {turboProfile.CpuPl2}W"
                    : "PL1: 160W | PL2: 200W";
                string turboGpu = GpuTooltip(turboProfile, gpuBoostEnabled);

                btnOffice.ToolTip = CreateTooltip("Office", "CPU Power Limits", officeCpu, "GPU Power Limits", officeGpu);
                btnGaming.ToolTip = CreateTooltip("Gaming", "CPU Power Limits", gamingCpu, "GPU Power Limits", gamingGpu);
                btnTurbo.ToolTip = CreateTooltip("Turbo",
                    "CPU Power Limits", turboCpu,
                    "GPU Power Limits", turboGpu);
            }
            else
            {
                btnOffice.ToolTip = "Office power profile — low power, quiet operation";
                btnGaming.ToolTip = "Gaming power profile — balanced performance";
                btnTurbo.ToolTip = "Turbo power profile — maximum performance";
            }
        }

        private static string CreateTooltip(string profile,
            string cpuSection, string cpuValues,
            string gpuSection, string gpuValues)
        {
            return $"{profile}\n\n{cpuSection}\n{cpuValues}\n\n{gpuSection}\n{gpuValues}";
        }

        public void loadSavedProfile()
        {
            // The running preset; an install older than presetProfile kept an index
            // (0 Eco, 1 Balanced, 2 Performance, 3 Extreme).
            string saved = Settings.Default.presetProfile;
            if (string.IsNullOrEmpty(saved))
                saved = Settings.Default.premadePreset switch { 0 => "Office", 3 => "Turbo", _ => "Gaming" };

            ShowPreset(PresetProfiles.Resolve(saved) ?? new PresetSelection(PresetCategory.Gaming, null));
        }

        #region Preset Selection

        // A category button shows the category's Default, the picker one of its profiles.
        // Only Apply applies.
        private void btnOffice_Click(object sender, RoutedEventArgs e) => ShowPreset(new PresetSelection(PresetCategory.Office, null));
        private void btnGaming_Click(object sender, RoutedEventArgs e) => ShowPreset(new PresetSelection(PresetCategory.Gaming, null));
        private void btnTurbo_Click(object sender, RoutedEventArgs e) => ShowPreset(new PresetSelection(PresetCategory.Turbo, null));

        private void btnAirVariant_Click(object sender, RoutedEventArgs e) => ShowVariant(CoolingVariant.Air);
        private void btnWaterVariant_Click(object sender, RoutedEventArgs e) => ShowVariant(CoolingVariant.Water);

        private void cbProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingPicker || cbProfile.SelectedItem is not ComboBoxItem { Tag: string key } || key == _selected.Key)
                return;

            if (PresetProfiles.Resolve(key) is { } selection)
                ShowPreset(selection);
        }

        /// <summary>
        /// Shows a preset's values without applying or persisting it: what runs, and what
        /// startup restores, changes only on Apply. Edits to the profile being left are
        /// kept, and the editor opens on the cooling half that would apply now.
        /// </summary>
        private void ShowPreset(PresetSelection selection)
        {
            SaveEditedProfile();
            _selected = selection;
            if (selection.Profile is { } profile)
                tuningEditor.Load(profile.Air, profile.Water, PresetProfiles.CurrentVariant, selection.Category);
            else
                tuningEditor.ShowDefaults(selection.Category);

            RefreshPresetChrome();
            updateStatus();
        }

        /// <summary>Switches the editor to the other cooling half of the shown profile.</summary>
        private void ShowVariant(CoolingVariant variant)
        {
            if (variant == tuningEditor.ShownVariant)
                return;

            SaveEditedProfile();
            tuningEditor.ShowVariant(variant);
            RefreshPresetChrome();
            updateStatus();
        }

        /// <summary>
        /// The category buttons, the profile picker and the editor for the shown preset. A
        /// Default is read-only: no editor, nothing to save, nothing to delete.
        /// </summary>
        private void RefreshPresetChrome()
        {
            Style? normal = FindResource("ProfileButtonStyle") as Style;
            Style? active = FindResource("ProfileButtonActiveStyle") as Style;
            btnOffice.Style = _selected.Category == PresetCategory.Office ? active : normal;
            btnGaming.Style = _selected.Category == PresetCategory.Gaming ? active : normal;
            btnTurbo.Style = _selected.Category == PresetCategory.Turbo ? active : normal;
            btnAirVariant.Style = tuningEditor.ShownVariant == CoolingVariant.Air ? active : normal;
            btnWaterVariant.Style = tuningEditor.ShownVariant == CoolingVariant.Water ? active : normal;

            FillProfilePicker();

            Visibility editable = IsEditingProfile ? Visibility.Visible : Visibility.Collapsed;
            customScroll.Visibility = editable;
            btnSave.Visibility = editable;
            btnUndo.Visibility = editable;
            btnDeleteProfile.IsEnabled = IsEditingProfile;
            tbProfileName.Text = _selected.Profile?.Name ?? string.Empty;
            RefreshPendingActions();
        }

        // Set while the picker is refilled, so the refill is not taken for a choice.
        private bool _fillingPicker;

        /// <summary>Lists the shown category's presets, Default first, and selects the shown one.</summary>
        private void FillProfilePicker()
        {
            _fillingPicker = true;
            try
            {
                cbProfile.Items.Clear();
                foreach (PresetSelection preset in PresetProfiles.Catalog.In(_selected.Category))
                {
                    var item = new ComboBoxItem
                    {
                        Content = preset.Profile?.Name ?? LocalizationService.Get(PowerProfile.DefaultName),
                        Tag = preset.Key
                    };
                    cbProfile.Items.Add(item);
                    if (preset.Key == _selected.Key)
                        cbProfile.SelectedItem = item;
                }
            }
            finally
            {
                _fillingPicker = false;
            }
        }

        private void updateStatus()
        {
            // Guard: UI may not be ready yet (e.g., called from OnNavigatedToAsync before layout)
            if (tuningEditor == null || tbPl1 == null)
                return;

            PresetTuningSummary shown = tuningEditor.Summarize();

            // Update GPU clock offset display from slider values
            if (tuningEditor.HasNvidia && GpuTuner.OwnsClocks)
            {
                tbCoreClock.Text = shown.GpuCoreClock;
                tbMemClock.Text = shown.GpuMemClock;
            }
            else
            {
                tbCoreClock.Text = "--";
                tbMemClock.Text = "--";
            }

            if (Family.TYPE == Family.ProcessorType.Amd_Apu)
            {
                tbPl1.Text = $"{shown.CpuSustained:F0} W";
                tbPl2.Text = $"{shown.CpuBoost:F0} W";
                tbTjMax.Text = $"{shown.CpuTjMax} °C";
                if (CpuVoltageEnabled)
                    tbCoOffset.Text = shown.CoOffset;
                tbGpuTgp.Text = $"{shown.GpuTgp:F0} W";
                tbGpuDb.Text = shown.GpuDynamicBoost ? $"+{shown.GpuDbOffset:F0} W" : "Off";
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                tbPl1.Text = $"{shown.IntelPl1:F0} W";
                tbPl2.Text = $"{shown.IntelPl2:F0} W";
                tbGpuTgp.Text = $"{shown.GpuTgp:F0} W";
                tbGpuDb.Text = shown.GpuDynamicBoost ? $"+{shown.GpuDbOffset:F0} W" : "Off";
            }

            ShowEffectiveBatteryLimits(shown);

            // The external tuner sets the GPU's power: UCU's TGP and boost numbers would not be what runs.
            if (GpuTuner.IsExternal)
            {
                tbGpuTgp.Text = GpuTuner.External!.DisplayName;
                tbGpuDb.Text = "--";
            }
        }

        /// <summary>
        /// On battery the firmware grants only its own ceiling and the app clamps
        /// its requests to the measured envelope (BatteryPowerPolicy), so the card
        /// must show what will actually be applied - "160 W -> 40 W" - instead of
        /// the preset's AC numbers. Field, 2026-11-02: Turbo showed 160 W SPL/FPL
        /// and 150 W TGP while the hardware sat at ~35/40 W.
        /// </summary>
        private void ShowEffectiveBatteryLimits(PresetTuningSummary shown)
        {
            if (System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
                != System.Windows.Forms.PowerLineStatus.Offline)
            {
                return;
            }

            bool intel = Family.TYPE == Family.ProcessorType.Intel;
            UCU.Core.Power.BatteryPowerPolicy.Envelope envelope =
                UCU.Core.Power.BatteryPowerPolicy.EnvelopeFor(intel);

            int requestedPl1 = (int)(intel ? shown.IntelPl1 : shown.CpuSustained);
            int requestedPl2 = (int)(intel ? shown.IntelPl2 : shown.CpuBoost);
            UCU.Core.Power.BatteryPowerPolicy.Verdict cpu =
                UCU.Core.Power.BatteryPowerPolicy.ClampCpu(requestedPl1, requestedPl2, onBattery: true, envelope.CpuWatts);
            UCU.Core.Power.BatteryPowerPolicy.GpuVerdict gpu =
                UCU.Core.Power.BatteryPowerPolicy.ClampGpu(
                    (int)shown.GpuTgp,
                    shown.GpuDynamicBoost ? (int)shown.GpuDbOffset : 0,
                    onBattery: true,
                    envelope.GpuWatts);

            tbPl1.Text = EffectiveWatt(requestedPl1, cpu.Pl1);
            tbPl2.Text = EffectiveWatt(requestedPl2, cpu.Pl2);
            tbGpuTgp.Text = EffectiveWatt((int)shown.GpuTgp, gpu.TgpWatts);
            tbGpuDb.Text = shown.GpuDynamicBoost
                ? (gpu.DbWatts > 0 ? $"+{gpu.DbWatts} W" : $"+{shown.GpuDbOffset:F0} W → Off")
                : "Off";
        }

        /// <summary>"40 W" when the request stands, "160 W → 40 W" when clamped.</summary>
        private static string EffectiveWatt(int requested, int applied) =>
            requested == applied ? $"{applied} W" : $"{requested} W → {applied} W";

        #endregion

        #region Apply

        private void btnApply_Click(object sender, RoutedEventArgs e) => _ = ApplySelectedProfileAsync();

        /// <summary>
        /// Applies the shown preset through the arbiter, the path the tray, the Performance
        /// button and automations take: firmware base mode, then the profile's half for the
        /// cooling now, and the arbiter persists it as the preset startup restores.
        /// </summary>
        private async Task ApplySelectedProfileAsync()
        {
            SaveEditedProfile();

            if (App.GetService<PresetArbiter>() is not { } arbiter)
                return;

            PresetSelection selection = _selected;
            DebugLog($"Apply: {selection.Key} ({selection.DisplayName})");
            _applying = true;
            RefreshPendingActions();
            try
            {
                PresetArbiterResult result = await arbiter.RequestAsync(PresetIntentSource.UserInterface, selection.Key).ConfigureAwait(true);
                if (!result.Applied)
                {
                    DebugLog($"Apply: not applied, {result.Reason}");
                    return;
                }

                ToastNotification.ShowToastNotification(
                    LocalizationService.Format("{0} Applied", selection.DisplayName), accent: selection.DisplayName);
                updateStatus();

                // The Extra GPU power unlock is the unlock's own: a preset apply leaves its
                // target and its rail currents alone. The card is only re-read, so a preset
                // that moved the EC's GPU ceiling still shows what the driver reports now.
                await RefreshRomOverrideAsync().ConfigureAwait(true);
            }
            finally
            {
                _applying = false;
                RefreshPendingActions();
            }
        }

        #endregion

        #region Profile Management

        /// <summary>
        /// Writes the editor into the shown half of the shown profile and stores the
        /// profiles; the status card then shows what was saved. A Default, or a profile
        /// deleted meanwhile, has nothing to save.
        /// </summary>
        private void SaveEditedProfile()
        {
            if (_selected.Profile is { } profile && PresetProfiles.Catalog.Profiles.Contains(profile))
            {
                tuningEditor.WriteShownHalf();
                PresetProfiles.Save(PresetProfiles.Catalog.Profiles);
                DebugLog($"Saved {_selected.DisplayName}, {tuningEditor.ShownVariant}");
            }

            _editorDirty = false;
        }

        /// <summary>
        /// Drops the editor's unsaved edits: the shown half is reloaded from the profile, which
        /// holds what was last saved (leaving a profile, switching tabs, Save and Apply all save).
        /// </summary>
        private void btnUndo_Click(object sender, RoutedEventArgs e)
        {
            if (_selected.Profile is not { } profile)
                return;

            tuningEditor.Load(profile.Air, profile.Water, tuningEditor.ShownVariant, profile.Category);
            _editorDirty = false;
            updateStatus();
            RefreshPendingActions();
        }

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            SaveEditedProfile();
            updateStatus();
            RefreshPendingActions();
            ShowPresetSnackbar(LocalizationService.Get("Preset saved"), _selected.DisplayName);
        }

        /// <summary>
        /// Adds a profile to the shown category as a copy of what is shown: a profile's two
        /// halves, or a Default's values in both, so tuning starts from where it stands.
        /// </summary>
        private void btnNewProfile_Click(object sender, RoutedEventArgs e)
        {
            SaveEditedProfile();

            var (air, water) = tuningEditor.Read();
            var profile = new PowerProfile
            {
                Category = _selected.Category,
                Name = UnusedProfileName(_selected.Category),
                Air = air,
                Water = water,
            };

            PresetProfiles.Save(PresetProfiles.Catalog.Profiles.Append(profile).ToList());
            ShowPreset(new PresetSelection(profile.Category, profile));
            tbProfileName.Focus();
            tbProfileName.SelectAll();
        }

        private void btnDeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            if (_selected.Profile is not { } profile)
                return;

            string question = LocalizationService.Format("Delete {0}?", _selected.DisplayName);
            if (System.Windows.MessageBox.Show(question, LocalizationService.Get("Delete"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            PresetProfiles.Save(PresetProfiles.Catalog.Profiles.Where(p => p != profile).ToList());

            // A running profile keeps running until the next apply, but startup restores
            // what the key names: point it at the category's Default instead of at nothing.
            if (PresetProfiles.Resolve(Settings.Default.presetProfile) is null)
            {
                Settings.Default.presetProfile = PowerProfileKey.ForDefault(profile.Category);
                Settings.Default.Save();
            }

            ShowPreset(new PresetSelection(profile.Category, null));
        }

        private void tbProfileName_LostFocus(object sender, RoutedEventArgs e) => RenameShownProfile();

        private void tbProfileName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                RenameShownProfile();
        }

        /// <summary>
        /// Takes the name field as the shown profile's name. A blank name, or one its
        /// category already uses (Default included), is refused and the old name shown.
        /// </summary>
        private void RenameShownProfile()
        {
            if (_selected.Profile is not { } profile)
                return;

            string name = tbProfileName.Text.Trim();
            if (name == profile.Name)
                return;

            if (name.Length == 0 || IsProfileNameTaken(profile.Category, name, except: profile))
            {
                tbProfileName.Text = profile.Name;
                return;
            }

            profile.Name = name;
            PresetProfiles.Save(PresetProfiles.Catalog.Profiles);
            FillProfilePicker();
        }

        private static bool IsProfileNameTaken(PresetCategory category, string name, PowerProfile? except = null) =>
            PresetProfiles.Catalog.In(category)
                .Where(p => p.Profile is null || p.Profile != except)
                .Any(p => string.Equals(p.Profile?.Name ?? PowerProfile.DefaultName, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>"Profile 1", "Profile 2", ...: the first one the category does not use.</summary>
        private static string UnusedProfileName(PresetCategory category)
        {
            string stem = LocalizationService.Get("Profile");
            int n = 1;
            while (IsProfileNameTaken(category, $"{stem} {n}"))
                n++;
            return $"{stem} {n}";
        }

        #endregion

        #region GPU power ceiling override (Extra GPU power)

        // The state comes from the engine: the display-driver key is HKLM and the
        // adapter restart is a LocalSystem act. Nothing here writes hardware directly.
        private UCU.Contracts.Capabilities.IGpuTuningCapability? _gpuTuning;
        private UCU.Contracts.GpuRomOverrideStateDto? _romOverride;
        private bool _romOverrideBusy;
        private string? _romOverrideError;

        // True while the renderer reflects the saved acknowledgement into the checkbox, so the
        // change handler does not save what it just loaded.
        private bool _reflectingRomConsent;

        // The platform gate (an NVIDIA driver key has no card without a card), set by the
        // visibility pass and combined with Power boost mode on every render.
        private bool _hasNvidia;

        // The rail currents are a separate, live NVAPI write: their own read, their own
        // apply, their own failure line. Nothing here restarts the GPU.
        private UCU.Contracts.GpuRailLimitsDto? _railLimits;
        private bool _railLimitsBusy;
        private string? _railLimitsError;
        private string? _railLimitsNote;
        private bool _railBinding;

        // The stock rails, the UI's own copy of what the engine ships
        // (RomOverrideLayout.Stock*MilliAmps in UCU.Hardware, which this project does not
        // reference). The slider floor is the stock rail; the TGP side of that judgement lives
        // in GpuUnlockVerdict, which the tests drive.
        private const int StockNvvddMilliamps = 210_000;
        private const int StockMsvddMilliamps = 60_000;
        private const int StockBoardInputMilliamps = 11_053;

        // An apply is followed by one short re-read pass: the EC republishes its own F7 budget
        // seconds after the write (measured 2026-11-18: 150 W back while the request stood at
        // 225 W), so the card would read the republish and name a shortfall the feature recovers
        // from by itself. While the pass runs the shortfall line stays quiet; its last read
        // renders with the window closed, so a shortfall that survived is still said.
        private static readonly TimeSpan[] PostApplyVerifySchedule =
        {
            TimeSpan.FromSeconds(3),
            TimeSpan.FromSeconds(8),
        };

        private int _postApplyVerifyRun;
        private bool _postApplyVerifying;

        // A read that finds the driver's laptop budget below the unlock's request has just asked
        // the engine's drift watch for the repair (the state verb nudges it), so the card re-reads
        // once instead of showing the republish it is about to fix. The window opens on that read
        // and closes when the single re-read below has rendered, so a budget that survives the
        // repair is still said. A running watch is nudged out of its sleep and writes at once; a
        // watch that had to be started ticks after the engine's 3 s first interval, so four
        // seconds covers both.
        private static readonly TimeSpan BudgetRepairWait = TimeSpan.FromSeconds(4);

        private bool _budgetRepairing;

        // The state the actions follow: the last read taken outside a hush window, so a read
        // that lands mid-repair (see <see cref="GpuUnlockVerdict.Settled"/>) cannot change what
        // the user can do. The numbers below still render from the live read.
        private string? _settledRomState;

        private async Task RefreshRomOverrideAsync()
        {
            _gpuTuning ??= App.GetService<UCU.Contracts.Capabilities.IGpuTuningCapability>();
            _romOverrideError = null;

            if (_gpuTuning == null)
            {
                _romOverride = null;
                RenderRomOverride();
                return;
            }

            try
            {
                _romOverride = await _gpuTuning.GetRomOverrideStateAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // A stopped engine or a refused verb is a state the card must show,
                // not a page failure.
                DebugLog($"GPU ROM override state unavailable: {ex.Message}");
                _romOverride = null;
            }

            // The EC republishes its own F7 seconds after the card is at the tier, and the drift
            // watch repairs it on its interval: a read that finds the budget short has just asked
            // the engine for that repair, so one re-read renders the repaired numbers instead of
            // the gap it is mending. A post-apply window already covers its own apply.
            if (!_budgetRepairing && !_postApplyVerifying
                && _romOverride?.Enabled == true
                && GpuUnlockVerdict.BudgetShort(_romOverride.RequestedLimitMilliwatts, _romOverride.BudgetMilliwatts))
            {
                _budgetRepairing = true;

                // The read that opened the window is the last one taken outside it: on a page
                // load it is the only read the actions can be settled from.
                _settledRomState ??= _romOverride?.State;
                _ = RepairBudgetAsync();
            }

            RenderRomOverride();

            // The rails are a second read of the same driver, so they follow the state:
            // the section is only usable while the unlock is applied.
            await RefreshRailLimitsAsync();
        }

        private void RenderRomOverride()
        {
            UCU.Contracts.GpuRomOverrideStateDto? state = _romOverride;
            bool busy = _romOverrideBusy;

            // What the user can do follows the last read taken outside a hush window: inside one
            // the read can answer Uncertain, which counts as unlockable, and the actions would
            // flash enabled and back (field, v0.9.14: an apply briefly enabled Unlock).
            _settledRomState = GpuUnlockVerdict.Settled(
                _settledRomState, state?.State, _postApplyVerifying || _budgetRepairing);

            bool unlocked = _settledRomState == UCU.Contracts.GpuRomOverrideStates.Unlocked;
            bool uncertain = _settledRomState == UCU.Contracts.GpuRomOverrideStates.Uncertain;
            bool blocked = _settledRomState == UCU.Contracts.GpuRomOverrideStates.Unsupported;
            bool canUnlock = _settledRomState != null && !unlocked && !blocked;

            // Both actions stay visible; each is gated separately and dimmed when off.
            // The acknowledgement survives a restart once given (Settings.Default), so the
            // confirmation dialog is what still guards the act; reflecting it here keeps the
            // checkbox honest without re-saving on every render.
            if (!_reflectingRomConsent && chkRomConsent.IsChecked != Settings.Default.GpuUnlockConsentGiven)
            {
                _reflectingRomConsent = true;
                try { chkRomConsent.IsChecked = Settings.Default.GpuUnlockConsentGiven; }
                finally { _reflectingRomConsent = false; }
            }

            bool consent = chkRomConsent.IsChecked == true;
            bool powerBoost = Settings.Default.EnablePowerBoostMode;

            // The card belongs to Power boost mode. With it off the card is gone - except while
            // an override is still live, where hiding it would hide the only way to remove a
            // driver-level change: then it shows one line and Restore stock, and no sliders.
            bool appliedWhileOff = !powerBoost && state?.Enabled == true;
            cardRomOverride.Visibility =
                _hasNvidia && (powerBoost || appliedWhileOff) ? Visibility.Visible : Visibility.Collapsed;
            tbRomPbmOffLine.Visibility = appliedWhileOff ? Visibility.Visible : Visibility.Collapsed;
            btnRomUnlock.Visibility = appliedWhileOff ? Visibility.Collapsed : Visibility.Visible;
            brRailDivider.Visibility = appliedWhileOff ? Visibility.Collapsed : Visibility.Visible;
            spRailSection.Visibility = appliedWhileOff ? Visibility.Collapsed : Visibility.Visible;

            // While an external tuner owns the GPU, UCU raises no ceiling of its own; removing one stays possible.
            bool unlockEnabled = !busy && canUnlock && powerBoost && consent && !GpuTuner.IsExternal;
            bool restoreEnabled = !busy && (unlocked || uncertain || appliedWhileOff);

            btnRomUnlock.IsEnabled = unlockEnabled;
            btnRomUnlock.Opacity = unlockEnabled ? 1.0 : 0.5;
            btnRomRestore.IsEnabled = restoreEnabled;
            btnRomRestore.Opacity = restoreEnabled ? 1.0 : 0.5;

            // The statement is what gates the actions beside it, so it is one row: the checkbox
            // on the left, the unlock pair on the right. The "still applied, feature off" state
            // has nothing to state, so the checkbox goes and Restore stock stands alone in that
            // row.
            bool statement = (canUnlock || unlocked || uncertain) && !appliedWhileOff;
            chkRomConsent.Visibility = statement ? Visibility.Visible : Visibility.Collapsed;
            chkRomConsent.IsEnabled = !busy;

            spRomBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

            // A state read that found the budget short has asked the drift watch for the repair,
            // so the card must not accuse itself of the gap it is mending: that sentence is
            // hushed while the repair this read triggered is outstanding, and the re-read below
            // renders with the window closed, so a budget that survived it is still named.
            bool mendingBudget = _budgetRepairing
                && GpuUnlockVerdict.BudgetShort(state?.RequestedLimitMilliwatts, state?.BudgetMilliwatts);

            // One line, and only where there is something to explain: a refusal, a partial
            // apply, a failed read, or the reason an action is dimmed. A clean unlock needs no
            // sentence — the values row on the status card is the state, and the buttons moved
            // when it changed. The "still applied with the feature off" state has its own line.
            string? line = busy || appliedWhileOff
                ? null
                : _romOverrideError != null
                    ? WithReason(LocalizationService.Get("The state could not be read back"), _romOverrideError)
                    : state == null
                        ? LocalizationService.Get("The engine service is not available, so the current state could not be read.")
                        : blocked
                            ? WithReason(
                                LocalizationService.Get("The override cannot be used on this machine.") + "\n" + LocalizationService.Get(
                                    "This is refused when the GPU's VBIOS is not the one this build was measured on, or when another tool already holds the override. This card never overwrites an override it did not write: remove it in that tool, then restart the GPU."),
                                state.Reason)
                            : uncertain
                                ? (mendingBudget
                                    ? null
                                    : WithReason(LocalizationService.Get("Partly applied: the change could not be verified."), state.Reason))
                                : canUnlock && !powerBoost
                                    ? LocalizationService.Get("Turn on Power boost mode in Settings first.")
                                    : canUnlock && !consent
                                        ? LocalizationService.Get("Tick the statement above first.")
                                        : null;

            // The card must never claim a number it does not enforce. The driver answers
            // min(request, budget) and the EC's cTGP caps that again, so a request the
            // machine does not deliver gets its own line with both numbers — the measured
            // cause is the EC refusing the cTGP offset.
            string? shortfall = busy
                ? null
                : GpuUnlockVerdict.Shortfall(
                    state?.RequestedLimitMilliwatts,
                    GpuUnlockVerdict.Enforced(
                        state?.RequestedLimitMilliwatts,
                        state?.BudgetMilliwatts,
                        state?.CurrentLimitMilliwatts),
                    _postApplyVerifying || _budgetRepairing);

            if (shortfall != null)
                line = line is null ? shortfall : line + "\n" + shortfall;

            tbRomOverrideNote.Text = line ?? string.Empty;
            tbRomOverrideNote.Visibility = string.IsNullOrEmpty(line) ? Visibility.Collapsed : Visibility.Visible;

            // The colour is decoration on a sentence that already says what is wrong.
            tbRomOverrideNote.Foreground = (System.Windows.Media.Brush)FindResource(
                !busy && (_romOverrideError != null || blocked || uncertain || shortfall != null)
                    ? "SystemFillColorCautionBrush"
                    : "TextFillColorSecondaryBrush");

            // The card's reads and its one write path follow this same state, so they re-render
            // with it.
            RenderRomStatusRow();
            RenderRailLimits();
        }

        private static string RomReasonLine(string? reason) =>
            string.IsNullOrWhiteSpace(reason) ? string.Empty : LocalizationService.Format("Reason: {0}", reason);

        private static string WithReason(string text, string? reason) =>
            string.IsNullOrWhiteSpace(reason) ? text : text + "\n" + RomReasonLine(reason);

        /// <summary>
        /// The unlock's numbers as the status card's second row: the driver's request and the
        /// laptop budget (named for what they are), plus the three rails, each the driver's own
        /// read-back rather than the tier's request. The row is keyed to
        /// <see cref="UCU.Contracts.GpuRomOverrideStateDto.Enabled"/>, not to the derived state: it is
        /// absent until the owner has unlocked at least once, and once enabled it renders whatever the
        /// numbers are — a number the driver could not be asked for stays "--" while the start-up
        /// re-apply settles. With it off, the card above already says what the GPU runs on. It is
        /// named in the slider's own vocabulary - TGP - while the driver's 250 W ceiling is
        /// permission, not a target, and is explained in the section's tooltip instead.
        ///
        /// The values carry no verdict colour: they are read-backs, and the failure text sits on
        /// the card's reason line (a refusal or an unverified state) and on the shortfall line
        /// (the machine enforcing less than was asked), so nothing here has to be decoded from a
        /// hue. A number that could not be read stays "--".
        /// </summary>
        private void RenderRomStatusRow()
        {
            UCU.Contracts.GpuRomOverrideStateDto? state = _romOverride;
            bool enabled = state?.Enabled == true;

            spRomStatusRow.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            if (!enabled)
                return;

            // The numbers are the unlock's own report, and they belong to the feature that owns
            // it: with Power boost mode off the row says why they are gone and what removes the
            // override, instead of measuring a feature the owner has switched off.
            bool powerBoost = Settings.Default.EnablePowerBoostMode;
            spRomStatusValues.Visibility = powerBoost ? Visibility.Visible : Visibility.Collapsed;
            tbRomStatusPbmOff.Visibility = powerBoost ? Visibility.Collapsed : Visibility.Visible;
            if (!powerBoost)
            {
                tbRomStatEnvelope.Visibility = Visibility.Collapsed;
                return;
            }

            tbRomStatRequest.Text = Watts(state!.RequestedLimitMilliwatts);
            tbRomStatBudget.Text = Watts(state.BudgetMilliwatts);
            tbRomStatNvvdd.Text = Amps(state.NvvddCurrentMilliamps, 0) + " A";
            tbRomStatMsvdd.Text = Amps(state.MsvddCurrentMilliamps, 0) + " A";
            tbRomStatBoard.Text = Amps(state.BoardInputCurrentMilliamps, 3) + " A";

            // The envelope, once: the EC's cTGP ceiling and what the machine enforces. The
            // request and the budget above are what the driver was asked; the EC's number is
            // the hardware limit they are clamped to, so it is named here and nowhere else.
            string? envelope = GpuUnlockVerdict.Envelope(
                state.CurrentLimitMilliwatts,
                state.RequestedLimitMilliwatts,
                GpuUnlockVerdict.Enforced(
                    state.RequestedLimitMilliwatts,
                    state.BudgetMilliwatts,
                    state.CurrentLimitMilliwatts));

            tbRomStatEnvelope.Text = envelope ?? string.Empty;
            tbRomStatEnvelope.Visibility = envelope is null ? Visibility.Collapsed : Visibility.Visible;
        }

        private static string Watts(int? milliwatts) =>
            milliwatts is int value ? (value / 1000.0).ToString("0.#") + " W" : "-- W";

        private void chkRomConsent_Changed(object sender, RoutedEventArgs e)
        {
            if (!_reflectingRomConsent
                && Settings.Default.GpuUnlockConsentGiven != (chkRomConsent.IsChecked == true))
            {
                Settings.Default.GpuUnlockConsentGiven = chkRomConsent.IsChecked == true;
                Settings.Default.Save();
            }

            RenderRomOverride();
        }

        /// <summary>
        /// The re-read pass after a successful apply. Bounded (the schedule) and idempotent: each
        /// pass is the same state read a navigation makes, so a newer apply owns the window and
        /// the older pass stops asking.
        /// </summary>
        private void BeginPostApplyVerify()
        {
            int run = ++_postApplyVerifyRun;
            _postApplyVerifying = true;

            // The apply's own read-back has already rendered and may have read the republished
            // budget. Rendering once more inside the window keeps that line off the card — same
            // dispatcher turn, so the paint never sees it.
            RenderRomOverride();
            _ = VerifyAfterApplyAsync(run);
        }

        private async Task VerifyAfterApplyAsync(int run)
        {
            for (int i = 0; i < PostApplyVerifySchedule.Length; i++)
            {
                await Task.Delay(PostApplyVerifySchedule[i]).ConfigureAwait(true);

                if (run != _postApplyVerifyRun)
                    return;   // a newer apply owns the window

                // The last pass is the verdict: with the window closed, a shortfall that survived
                // the recovery shows instead of being hushed.
                _postApplyVerifying = i < PostApplyVerifySchedule.Length - 1;
                await RefreshRomOverrideAsync().ConfigureAwait(true);
            }
        }

        /// <summary>
        /// The one re-read after a state read found the driver's budget below the unlock's
        /// request. It waits for the drift watch the read nudged to have had its tick, re-reads
        /// once (still hushed), then closes the window on the same state: a budget that survived
        /// the repair is named instead of hushed. Only the state read plus a render — the repair
        /// stays the watch's <c>WatchBudget</c> write.
        /// </summary>
        private async Task RepairBudgetAsync()
        {
            await Task.Delay(BudgetRepairWait).ConfigureAwait(true);

            // The re-read renders hushed; the window then closes on that same state, so a budget
            // that survived the repair is said instead of staying hushed.
            await RefreshRomOverrideAsync().ConfigureAwait(true);

            _budgetRepairing = false;
            RenderRomOverride();
        }

        private async void btnRomUnlock_Click(object sender, RoutedEventArgs e) =>
            await RunRomOverrideAsync(restore: false);

        private async void btnRomRestore_Click(object sender, RoutedEventArgs e) =>
            await RunRomOverrideAsync(restore: true);

        private async Task RunRomOverrideAsync(bool restore)
        {
            if (_romOverrideBusy || _gpuTuning == null || _romOverride == null)
                return;

            bool unlocked = _romOverride.State == UCU.Contracts.GpuRomOverrideStates.Unlocked;
            bool uncertain = _romOverride.State == UCU.Contracts.GpuRomOverrideStates.Uncertain;

            // The buttons are already gated visually; re-check so a stale frame cannot
            // fire an act the card was showing as unavailable.
            if (restore
                ? !(unlocked || uncertain || _romOverride.Enabled)
                : !(Settings.Default.EnablePowerBoostMode && chkRomConsent.IsChecked == true))
            {
                return;
            }

            string question = restore
                ? LocalizationService.Get("Restore the stock GPU power limit?")
                : LocalizationService.Get("Apply the extra GPU power override?");
            string body = restore
                ? LocalizationService.Get("This removes the driver-level override and restarts the GPU. The screen goes blank, and any running game or GPU workload will close.")
                : LocalizationService.Get("This changes a driver-level power setting and restarts the GPU. The screen goes blank, and any running game or GPU workload will close. Restore stock undoes it.");

            Window? owner = Window.GetWindow(this);
            MessageBoxResult answer = owner != null
                ? MessageBox.Show(owner, body, question, MessageBoxButton.YesNo, MessageBoxImage.Warning)
                : MessageBox.Show(body, question, MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
                return;

            _romOverrideBusy = true;
            _romOverrideError = null;
            RenderRomOverride();

            try
            {
                // The verb ends in the engine's pnputil restart of the GPU: park hardware
                // monitoring across it (the guard holds the park through the driver
                // cooldown), or a poll lands on a dead NVML handle and kills the process.
                UCU.Contracts.Capabilities.IGpuTuningCapability tuning = _gpuTuning;

                // The unlock aims at the TGP the page would apply: a profile's slider
                // is the owner's intention, while a Default hands its TGP to the
                // firmware, so the engine's measured target stands there. The engine accepts
                // the stock ceiling up to its tier ceiling, so 200 W is a target too — below
                // the stock ceiling the preset carries none and the old target stands.
                int? targetTgp = IsEditingProfile
                    ? GpuUnlockVerdict.UnlockTarget((int)Math.Round(tuningEditor.GpuTgp * 1000))
                    : null;

                _romOverride = await GpuDeviceRestartGuard.RunAsync(
                    App.GetService<IHardwareMonitoringService>(),
                    () => tuning.SetRomOverrideAsync(!restore, targetTgp)).ConfigureAwait(true);
                DebugLog($"GPU ROM override: asked {(!restore ? "unlock" : "restore")}, engine answered {_romOverride.State}");

                // The EC now runs at the target, so the slider is moved onto it — on a real
                // apply only: a restore leaves the preset's TGP standing, as a preset apply
                // leaves the unlock's target standing.
                if (!restore && targetTgp is int target
                    && _romOverride.State == UCU.Contracts.GpuRomOverrideStates.Unlocked)
                {
                    tuningEditor.ShowUnlockTarget(target);
                }
            }
            catch (Exception ex)
            {
                // The adapter restart alone may take 60 s, so a transport timeout is
                // not a verdict: report it, then read the real state back.
                DebugLog($"GPU ROM override failed: {ex.Message}");
                _romOverrideError = ex.Message;

                try
                {
                    _romOverride = await _gpuTuning.GetRomOverrideStateAsync().ConfigureAwait(true);
                }
                catch (Exception reread)
                {
                    DebugLog($"GPU ROM override re-read failed: {reread.Message}");
                }
            }
            finally
            {
                _romOverrideBusy = false;
                RenderRomOverride();

                // The unlock rewrote the driver's own policy, and that policy is where the
                // sliders get their bounds: without this read they would keep the stock range
                // and stay inert until the page was reloaded.
                await RefreshRailLimitsAsync();
            }

            // The apply recovered from before this pass ends; the card reads it back instead of
            // naming the EC's republish a shortfall.
            if (!restore && _romOverride?.State == UCU.Contracts.GpuRomOverrideStates.Unlocked)
                BeginPostApplyVerify();
        }

        #endregion

        #region GPU rail current limits (Extra GPU power, advanced)

        /// <summary>
        /// The sliders' read: the current each rail carries and the policy range the driver
        /// bounds it by. Read separately from the override state because a refusal here must
        /// disable three controls, not a whole card.
        /// </summary>
        private async Task RefreshRailLimitsAsync()
        {
            _gpuTuning ??= App.GetService<UCU.Contracts.Capabilities.IGpuTuningCapability>();
            _railLimitsError = null;

            if (_gpuTuning == null)
            {
                _railLimits = null;
                RenderRailLimits();
                return;
            }

            try
            {
                _railLimits = await _gpuTuning.GetRailLimitsAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // A transport failure is reported as one, never rendered as "stock".
                DebugLog($"GPU rail limits unavailable: {ex.Message}");
                _railLimits = null;
                _railLimitsError = ex.Message;
            }

            RenderRailLimits();
        }

        private void RenderRailLimits()
        {
            bool applied = _romOverride?.State == UCU.Contracts.GpuRomOverrideStates.Unlocked
                           || _romOverride?.State == UCU.Contracts.GpuRomOverrideStates.Uncertain;

            UCU.Contracts.GpuRailLimitsDto? rails = _railLimits;
            bool bounded;
            _railBinding = true;
            try
            {
                bounded =
                    BindRail(sdRailNvvdd, rails?.NvvddMilliamps, StockNvvddMilliamps, rails?.NvvddMinMilliamps, rails?.NvvddMaxMilliamps) &
                    BindRail(sdRailMsvdd, rails?.MsvddMilliamps, StockMsvddMilliamps, rails?.MsvddMinMilliamps, rails?.MsvddMaxMilliamps) &
                    BindRail(sdRailBoardInput, rails?.BoardInputMilliamps, StockBoardInputMilliamps, rails?.BoardInputMinMilliamps, rails?.BoardInputMaxMilliamps);
            }
            finally
            {
                _railBinding = false;
            }

            // Dimmed as one group, so "not available" never looks like three unrelated
            // controls that happen to be off. Apply limits sits outside that group, so it
            // carries the same state on itself.
            bool usable = applied && bounded && !_railLimitsBusy;
            spRailControls.IsEnabled = usable;
            btnRailApply.Opacity = usable ? 1.0 : 0.5;
            RefreshRailApply();

            string? refusal = _railLimitsError ?? rails?.Reason;
            tbRailReason.Text = RomReasonLine(refusal);
            tbRailReason.Visibility = string.IsNullOrEmpty(tbRailReason.Text) ? Visibility.Collapsed : Visibility.Visible;

            // No line of their own: a refusal or a failed read is what the row has to explain.
            // Silence otherwise.
            tbRailNote.Text = !applied
                ? LocalizationService.Get("Available once Extra GPU power is unlocked.")
                : !bounded
                    ? LocalizationService.Get("The current limits could not be read.")
                    : _railLimitsNote ?? string.Empty;
            tbRailNote.Visibility = string.IsNullOrEmpty(tbRailNote.Text) ? Visibility.Collapsed : Visibility.Visible;

            UpdateRailReadouts();
        }

        /// <summary>
        /// One rail's slider bounds and position. The floor is the stock rail, not the driver's
        /// own minimum: below stock the unlock cannot take the board past its stock 175 W ROM
        /// ceiling, so those values would change nothing. The driver's policy maximum still caps
        /// the slider (294 / 84 / 17.021 A after an unlock). False when a number is missing — a
        /// guessed range is worse than a disabled row.
        /// </summary>
        private static bool BindRail(Slider slider, int? current, int stockMilliAmps, int? policyMin, int? policyMax)
        {
            if (current is not int value || policyMin is not int low || policyMax is not int high || high < low)
                return false;

            slider.Minimum = Math.Min(Math.Max(stockMilliAmps, low), high);
            slider.Maximum = high;
            slider.Value = Math.Clamp(value, slider.Minimum, high);
            return true;
        }

        /// <summary>Each rail's value column carries what it draws now; its description carries
        /// the range the slider spans — stock up to the driver's own maximum.</summary>
        private void UpdateRailReadouts()
        {
            UCU.Contracts.GpuRailLimitsDto? rails = _railLimits;
            UpdateRail(lblRailNvvdd, tbRailNvvdd, sdRailNvvdd, rails?.NvvddMinMilliamps, rails?.NvvddMaxMilliamps, StockNvvddMilliamps, 0);
            UpdateRail(lblRailMsvdd, tbRailMsvdd, sdRailMsvdd, rails?.MsvddMinMilliamps, rails?.MsvddMaxMilliamps, StockMsvddMilliamps, 0);
            UpdateRail(lblRailBoardInput, tbRailBoardInput, sdRailBoardInput, rails?.BoardInputMinMilliamps, rails?.BoardInputMaxMilliamps, StockBoardInputMilliamps, 3);
        }

        private static void UpdateRail(TextBlock value, TextBlock range, Slider slider, int? min, int? max, int stock, int decimals)
        {
            string format = AmpsFormat(decimals);
            value.Text = (slider.Value / 1000.0).ToString(format) + " A";

            range.Text = min is int low && max is int high
                ? LocalizationService.Format(
                    "Range {0}-{1} A",
                    (Math.Max(low, stock) / 1000.0).ToString(format),
                    (high / 1000.0).ToString(format))
                : "-- A";
        }

        /// <summary>The value a slider stands for, snapped to the precision it displays.</summary>
        private static int Quantize(double milliAmps, int decimals) => decimals switch
        {
            0 => (int)Math.Round(milliAmps / 1000.0) * 1000,
            1 => (int)Math.Round(milliAmps / 100.0) * 100,
            _ => (int)Math.Round(milliAmps),
        };

        private static string AmpsFormat(int decimals) => decimals switch
        {
            0 => "0",
            1 => "0.0",
            _ => "0.000",
        };

        private static string Amps(int? milliAmps, int decimals) => milliAmps is int value
            ? (value / 1000.0).ToString(AmpsFormat(decimals))
            : "--";

        private void RailSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            // Bounds are set while the card renders too, so this handler must not react to its
            // own bind: only a user's move clears the note.
            if (_railBinding)
                return;

            _railLimitsNote = null;
            UpdateRailReadouts();
            RefreshRailApply();
        }

        /// <summary>Apply limits is lit only while the rows are usable and a slider moved.</summary>
        private void RefreshRailApply() =>
            btnRailApply.IsEnabled = spRailControls.IsEnabled && RailSlidersMoved();

        /// <summary>
        /// A slider stands somewhere other than what the driver carries now, compared at the
        /// precision each row shows and writes.
        /// </summary>
        private bool RailSlidersMoved() => _railLimits is { } rails
            && (Moved(sdRailNvvdd, rails.NvvddMilliamps, 0)
                || Moved(sdRailMsvdd, rails.MsvddMilliamps, 0)
                || Moved(sdRailBoardInput, rails.BoardInputMilliamps, 3));

        private static bool Moved(Slider slider, int? current, int decimals) =>
            current is not int value || Quantize(slider.Value, decimals) != Quantize(value, decimals);

        private async void btnRailApply_Click(object sender, RoutedEventArgs e) => await ApplyRailLimitsAsync();

        /// <summary>
        /// The rails' own Apply: the sliders are the owner's choice, and this write is what carries
        /// it to the driver. It is the whole act - no preset is read and none is saved, because the
        /// three currents are machine-wide and stand on their own. The driver keeps a successful
        /// write for the next boot (the engine's <c>rails.txt</c>), which is the existing path.
        ///
        /// Scoped to the unlock: the rails live in the policy it raises, so with no unlock applied
        /// the row is dimmed and the note under it says why. A refusal goes on the row's reason
        /// line, a transport failure too — never a silent Apply.
        /// </summary>
        private async Task ApplyRailLimitsAsync()
        {
            // A rail row whose numbers were never read, or whose bounds did not bind, is not
            // written: its sliders would carry defaults. The card already says why it is inert.
            if (_gpuTuning == null || _romOverride?.Enabled != true
                || _railLimits is not { Reason: null } || _railLimitsBusy || !spRailControls.IsEnabled)
            {
                return;
            }

            _railLimitsBusy = true;
            _railLimitsError = null;
            _railLimitsNote = null;
            RenderRailLimits();

            try
            {
                UCU.Contracts.GpuRailLimitsDto answer = await _gpuTuning.SetRailLimitsAsync(
                    Quantize(sdRailNvvdd.Value, 0),
                    Quantize(sdRailMsvdd.Value, 0),
                    Quantize(sdRailBoardInput.Value, 3)).ConfigureAwait(true);

                if (answer.Reason == null)
                {
                    _railLimits = answer;
                    _railLimitsNote = LocalizationService.Format(
                        "Applied: {0} A GPU, {1} A memory, {2} A board input",
                        Amps(answer.NvvddMilliamps, 0), Amps(answer.MsvddMilliamps, 0), Amps(answer.BoardInputMilliamps, 3));
                }
                else
                {
                    // A refusal carries no numbers: keep the ones on screen and say why.
                    _railLimitsError = answer.Reason;
                }
            }
            catch (Exception ex)
            {
                // A transport failure is not a verdict: report it, and let the read-back below
                // show what the rails carry now.
                DebugLog($"GPU rail limits write failed: {ex.Message}");
                _railLimitsError = ex.Message;
            }
            finally
            {
                _railLimitsBusy = false;
                RenderRailLimits();
            }

            // The status card's row reads the rails from the override state, so it follows a
            // successful write. A failure keeps its own line, which that read would clear.
            if (_railLimitsError == null)
                await RefreshRomOverrideAsync().ConfigureAwait(true);
        }

        #endregion
    }
}
