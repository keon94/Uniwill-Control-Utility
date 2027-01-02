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
using UCU.Platform;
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
            _halves = new CoolingHalves(tuningEditor);
            tuningEditor.GpuUnlock.StateChanged += (_, _) => RenderRomStatusRow();
            _ = Tablet.TabletDevices;
        }

        // The shown profile's Air and Water halves under the editor (none for a Default).
        private readonly CoolingHalves _halves;

        public async Task OnNavigatedToAsync()
        {
            try
            {
                // Subscribe to DiagnosticLogger events so deep code (EC, NVML) posts to our UI log
                DiagnosticLogger.OnMessage += DiagnosticLogger_OnMessage;
                GpuTuner.Changed += OnGpuTunerChanged;
                PresetProfileApplier.Applied += OnPresetApplied;
                PresetApplyReport.LatestChanged += OnPresetApplied;
                AdaptiveGame.Changed += OnAdaptiveGameChanged;
                _ = ShowLightBarRowAsync();

                // The tuning cards: which ones this machine shows, the GPU power gate, and the
                // sliders' limits. The status card's rows follow the same platform.
                await tuningEditor.RefreshAsync().ConfigureAwait(true);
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

                RefreshGameNote();

                OpenRequestedTuningSection();

                // The GPU power-ceiling card reads the driver key through the engine,
                // so its state is re-read on every navigation. Not awaited: the page
                // must not wait on the engine to finish painting.
                _ = tuningEditor.GpuUnlock.RefreshRomOverrideAsync();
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
            PresetApplyReport.LatestChanged -= OnPresetApplied;
            AdaptiveGame.Changed -= OnAdaptiveGameChanged;
            return Task.CompletedTask;
        }

        private void DiagnosticLogger_OnMessage(string line)
        {
            // Only show messages from files relevant to GPU power control debugging.
            // Filters out Adaptive game-detection spam, fan polling, etc.
            if (line.Contains("[RyzenAdj_To_UCU.") ||
                line.Contains("[NvTuning.") ||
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
            // A shown profile keeps its saved offsets unless both are zero. Not a game's own:
            // they are not this preset's to keep.
            if (!AdaptiveGame.ReplacesPreset)
                tuningEditor.ReadBackGpuClockOffsets();

            updateStatus();
            RefreshGameNote();
        }

        /// <summary>A game may start or end while this page is open.</summary>
        private void OnAdaptiveGameChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(() =>
            {
                RefreshGameNote();
                RefreshPendingActions();
            });

        /// <summary>Says what a running game uses in place of the user's preset, and that Apply waits for it.</summary>
        private void RefreshGameNote()
        {
            string? note = AdaptiveGame.Current is not { } game || !AdaptiveGame.ReplacesPreset ? null
                : AdaptiveGame.Preset is { } key
                    ? LocalizationService.Format("{0} is running for {1}. If you apply another preset, it takes effect when the game closes.", PresetProfileApplier.DisplayName(key), game)
                    : LocalizationService.Format("{0} uses its own CPU and GPU settings. If you apply a preset, it takes effect when the game closes.", game);
            if (note == (GameNote.IsOpen ? GameNote.Message : null))
                return;

            // Closed first: an open InfoBar does not reliably redraw a new message.
            GameNote.IsOpen = false;
            GameNote.Message = note ?? string.Empty;
            if (note is not null)
                Dispatcher.InvokeAsync(() => GameNote.IsOpen = GameNote.Message.Length > 0, DispatcherPriority.Background);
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
        /// apply wrote (or, for one that waits for a game to end, not chosen yet), or the editor
        /// holds edits to the half that applies now or to the lighting.
        /// </summary>
        private void RefreshPendingActions()
        {
            bool editsApplyNow = (_editorDirty && tuningEditor.ShownVariant == PresetProfiles.CurrentVariant) || _lightingDirty;
            bool toApply = PresetChoice.Waits(_selected.Key)
                ? _selected.Key != Settings.Default.presetProfile
                : PresetProfileApplier.StampOf(_selected) != PresetProfileApplier.LastAppliedStamp;
            btnApply.IsEnabled = !_applying && (editsApplyNow || toApply);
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
        /// The status card's clock offsets: shown only while UCU tunes the clocks (App-based).
        /// </summary>
        private void applyStatusGpuRows()
        {
            bool gpuClockEnabled = GpuTuner.OwnsClocks;
            tbCoreLabel.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;
            tbCoreClock.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;
            tbMemLabel.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;
            tbMemClock.Visibility = gpuClockEnabled ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// The option moved (here or in Settings): the status and the unlock follow; the
        /// tuning card follows on its own.
        /// </summary>
        private void OnGpuTunerChanged(object? sender, EventArgs e) => Dispatcher.Invoke(() =>
        {
            applyStatusGpuRows();
            updateStatus();
            _ = tuningEditor.GpuUnlock.RefreshRomOverrideAsync();
        });

        private void setProfileTooltips()
        {
            CoolingVariant cooling = tuningEditor.ShowsWaterCooling ? CoolingVariant.Water : CoolingVariant.Air;
            (string sustained, string boost) = Family.TYPE == Family.ProcessorType.Intel ? ("PL1", "PL2") : ("Sustained", "Boost");

            btnOffice.ToolTip = Describe(PresetCategory.Office, "Office");
            btnGaming.ToolTip = Describe(PresetCategory.Gaming, "Gaming");
            btnTurbo.ToolTip = Describe(PresetCategory.Turbo, cooling == CoolingVariant.Water ? "Turbo (water)" : "Turbo (air)");

            string Describe(PresetCategory category, string name)
            {
                if (ThisLaptop.StockMode(category, cooling) is not { } stock)
                    return name;

                string dynamicBoost = stock.DynamicBoost > 0 ? $"On (+{stock.DynamicBoost}W)" : "Off";
                return CreateTooltip(name,
                    "CPU Power Limits", $"{sustained}: {stock.CpuSustained}W | {boost}: {stock.CpuBoost}W",
                    "GPU Power Limits", $"TGP: {stock.GpuTgp}W | Dynamic Boost: {dynamicBoost}");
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

        private void variantTabs_ShownChanged(object? sender, CoolingVariant variant) => ShowVariant(variant);

        /// <summary>The other half's values become an unsaved edit: Save keeps them, Undo drops them.</summary>
        private void variantTabs_CopyRequested(object? sender, CoolingVariant from) => _halves.CopyFrom(from);

        private void profilePicker_ProfileSelected(object? sender, string name)
        {
            if (Named(name) is { } selection && selection.Key != _selected.Key)
                ShowPreset(selection);
        }

        /// <summary>The shown category's preset of this name; the Default by its stored name.</summary>
        private PresetSelection? Named(string name) =>
            PresetProfiles.Catalog.In(_selected.Category).FirstOrDefault(p => (p.Profile?.Name ?? PowerProfile.DefaultName) == name);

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
            {
                _halves.Load(profile.Air, profile.Water, PresetProfiles.CurrentVariant, selection.Category);
                ShowLighting(profile);
            }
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
            _halves.Show(variant);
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
            variantTabs.Shown = tuningEditor.ShownVariant;

            ShowProfiles();

            Visibility editable = IsEditingProfile ? Visibility.Visible : Visibility.Collapsed;
            customScroll.Visibility = editable;
            variantTabs.Visibility = editable;
            tbVariantNote.Visibility = editable;
            btnSave.Visibility = editable;
            btnUndo.Visibility = editable;
            RefreshPendingActions();
        }

        /// <summary>Lists the shown category's presets, Default first, and selects the shown one.</summary>
        private void ShowProfiles() =>
            profilePicker.Show(
                new[] { PowerProfile.DefaultName },
                PresetProfiles.Catalog.In(_selected.Category).Select(p => p.Profile?.Name).OfType<string>(),
                _selected.Profile?.Name ?? PowerProfile.DefaultName);

        private void updateStatus()
        {
            // Guard: UI may not be ready yet (e.g., called from OnNavigatedToAsync before layout)
            if (tuningEditor == null || tbPl1 == null)
                return;

            PresetTuningSummary shown = tuningEditor.Summarize();

            // Limits left to the system have a number only where the vendor says what it is.
            bool stockKnown = ThisLaptop.HasStockPower;
            string system = LocalizationService.Get("System");
            string CpuWatts(double watts) => stockKnown || !shown.CpuPowerFromSystem ? $"{watts:F0} W" : system;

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
                tbPl1.Text = CpuWatts(shown.CpuSustained);
                tbPl2.Text = CpuWatts(shown.CpuBoost);
                tbTjMax.Text = shown.CpuPowerFromSystem ? LocalizationService.Get("System") : $"{shown.CpuTjMax} °C";
                if (CpuVoltageEnabled)
                    tbCoOffset.Text = shown.CoOffset;
                tbGpuTgp.Text = stockKnown ? $"{shown.GpuTgp:F0} W" : system;
                tbGpuDb.Text = !stockKnown ? system : shown.GpuDynamicBoost ? $"+{shown.GpuDbOffset:F0} W" : "Off";
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                tbPl1.Text = CpuWatts(shown.IntelPl1);
                tbPl2.Text = CpuWatts(shown.IntelPl2);
                tbGpuTgp.Text = stockKnown ? $"{shown.GpuTgp:F0} W" : system;
                tbGpuDb.Text = !stockKnown ? system : shown.GpuDynamicBoost ? $"+{shown.GpuDbOffset:F0} W" : "Off";
            }

            ShowEffectiveBatteryLimits(shown);

            // Power limits off: the system's own run, not the numbers kept in the profile.
            if (shown.CpuPowerFromSystem && Family.TYPE is Family.ProcessorType.Amd_Apu or Family.ProcessorType.Intel)
                tbPl1.Text = tbPl2.Text = LocalizationService.Get("System");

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
            if (!ThisLaptop.HasStockPower || System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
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
                PresetArbiterResult result = await PresetChoice.RequestAsync(arbiter, selection.Key).ConfigureAwait(true);
                if (PresetChoice.Message(result, selection.DisplayName) is { } message)
                    ToastNotification.ShowToastNotification(message, accent: selection.DisplayName);

                updateStatus();
                if (!result.Applied)
                {
                    DebugLog($"Apply: not applied, {result.Reason}");
                    return;
                }

                // The Extra GPU power unlock is the unlock's own: a preset apply leaves its
                // target and its rail currents alone. The card is only re-read, so a preset
                // that moved the EC's GPU ceiling still shows what the driver reports now.
                await tuningEditor.GpuUnlock.RefreshRomOverrideAsync().ConfigureAwait(true);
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
                WriteLighting(profile);
                PresetProfiles.Save(PresetProfiles.Catalog.Profiles);
                DebugLog($"Saved {_selected.DisplayName}, {tuningEditor.ShownVariant}");
            }

            _editorDirty = false;
            _lightingDirty = false;
        }

        /// <summary>
        /// Drops the editor's unsaved edits: the shown half is reloaded from the profile, which
        /// holds what was last saved (leaving a profile, switching tabs, Save and Apply all save).
        /// </summary>
        private void btnUndo_Click(object sender, RoutedEventArgs e)
        {
            if (_selected.Profile is not { } profile)
                return;

            _halves.Load(profile.Air, profile.Water, tuningEditor.ShownVariant, profile.Category);
            ShowLighting(profile);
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
        private void profilePicker_ProfileAdded(object? sender, string name)
        {
            SaveEditedProfile();

            var (air, water) = tuningEditor.Read();
            var profile = new PowerProfile
            {
                Category = _selected.Category,
                Name = name,
                Air = air,
                Water = water,
                KeyboardProfile = _selected.Profile?.KeyboardProfile,
                LightBarProfile = _selected.Profile?.LightBarProfile,
            };

            PresetProfiles.Save(PresetProfiles.Catalog.Profiles.Append(profile).ToList());
            ShowPreset(new PresetSelection(profile.Category, profile));
        }

        /// <summary>The picker has checked the name is free in the category, Default included.</summary>
        private void profilePicker_ProfileRenamed(object? sender, CurveProfileRename rename)
        {
            if (Named(rename.From)?.Profile is not { } profile)
                return;

            profile.Name = rename.To;
            PresetProfiles.Save(PresetProfiles.Catalog.Profiles);
            ShowProfiles();
        }

        /// <summary>The picker has asked to confirm.</summary>
        private void profilePicker_ProfileDeleted(object? sender, string name)
        {
            if (Named(name)?.Profile is not { } profile)
                return;

            PresetProfiles.Save(PresetProfiles.Catalog.Profiles.Where(p => p != profile).ToList());

            // A running profile keeps running until the next apply, but startup restores
            // what the key names: point it at the category's Default instead of at nothing.
            if (PresetProfiles.Resolve(Settings.Default.presetProfile) is null)
            {
                Settings.Default.presetProfile = PowerProfileKey.ForDefault(profile.Category);
                Settings.Default.Save();
            }

            if (profile == _selected.Profile)
                ShowPreset(new PresetSelection(profile.Category, null));
            else
                ShowProfiles();
        }

        #endregion

        #region Extra GPU power status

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
            UCU.Contracts.GpuRomOverrideStateDto? state = tuningEditor.GpuUnlock.State;
            bool enabled = state?.Enabled == true;

            spRomStatusRow.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            if (!enabled)
                return;

            tbRomStatRequest.Text = Watts(state!.RequestedLimitMilliwatts);
            tbRomStatBudget.Text = Watts(state.BudgetMilliwatts);
            tbRomStatNvvdd.Text = GpuUnlockCard.Amps(state.NvvddCurrentMilliamps, 0) + " A";
            tbRomStatMsvdd.Text = GpuUnlockCard.Amps(state.MsvddCurrentMilliamps, 0) + " A";
            tbRomStatBoard.Text = GpuUnlockCard.Amps(state.BoardInputCurrentMilliamps, 3) + " A";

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

        #endregion
    }
}
