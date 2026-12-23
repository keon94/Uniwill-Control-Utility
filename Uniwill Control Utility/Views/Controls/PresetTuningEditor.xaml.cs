using Serilog;
using System;
using System.Collections.Generic;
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
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// A preset's CPU and GPU tuning cards (AMD, Intel, NVIDIA), editing one cooling half at a
    /// time, for the Presets page and Adaptive Mode alike.
    ///
    /// The halves given to <see cref="Load"/> are edited in place: the shown half takes the
    /// controls' values when the editor moves to the other half, and on
    /// <see cref="WriteShownHalf"/> and <see cref="Read"/>. Without halves
    /// (<see cref="ShowDefaults"/>) the cards hold a category's Default values, read-only.
    /// </summary>
    public partial class PresetTuningEditor : UserControl, ICoolingHalfEditor
    {
        // The halves being edited (null while a Default is shown), which one the controls show,
        // and the category whose Default values a never-saved half starts from.
        private CustomPreset? _air;
        private CustomPreset? _water;
        private CoolingVariant _shown = CoolingVariant.Air;
        private PresetCategory _defaultsCategory = PresetCategory.Gaming;

        // The XAML's own slider values raise ValueChanged before every element exists.
        private readonly bool _ready;

        // Above zero while code moves the controls, so only the user's changes count as edits.
        private int _quiet;

        // The V-F curve editor window, when open; the curve itself lives in the edited half.
        private Views.Windows.VfCurveEditorWindow? _vfEditorWindow;
        private bool _userTouchedCoreSlider; // true when the core clock slider moved since the values were loaded

        // Stored profile values for status card (independent of slider UI state).
        private double _profileSustained = 75;
        private double _profileBoost = 85;
        private int _profileTjMax = 95;
        private int _profileCoCcd0 = 0;
        private int _profileCoCcd1 = 0;
        private double _profileGpuTgp = 150;
        private bool _profileGpuDb = false;
        private double _profileGpuDbOffset = 0;
        private double _profileIntelPl1 = 45;
        private double _profileIntelPl2 = 60;

        // Per-core CO state: the map the user configured, the mode to go back to if the
        // per-core dialog is cancelled, and the topology read once for this editor.
        private int[] _coPerCore = Array.Empty<int>();
        private CpuCoMode _coModeBeforePerCore = CpuCoMode.Unified;
        private CpuTopology? _coTopology;

        private CpuTopology CoTopology => _coTopology ??= CpuTopologyReader.Read();

        // Set while the switch is moved to match the setting, so that is not taken for a click.
        private bool _syncingGpuTuning;

        // Voltage control (Curve Optimizer) is AMD-only and gated by the EnableCpuVoltageControl setting.
        private static bool CpuVoltageEnabled => Settings.Default.EnableCpuVoltageControl;

        public PresetTuningEditor()
        {
            InitializeComponent();
            ConfigureFrequency();
            _ready = true;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        /// <summary>Raised when the user edits any value (not when code loads, clamps or syncs them).</summary>
        public event EventHandler? Edited;

        /// <summary>
        /// Raised after the V-F curve editor stored a curve in the half it was opened on, which
        /// may no longer be the shown one: the host persists the halves.
        /// </summary>
        public event EventHandler? VfCurveSaved;

        public CoolingVariant ShownVariant => _shown;

        /// <summary>
        /// Shows the half's fan and cooling curves. Adaptive Mode leaves this off: a game has
        /// its own Fan Control and Hydro UI cards.
        /// </summary>
        public bool ShowCurves
        {
            get => cardCurves.Visibility == Visibility.Visible;
            set => cardCurves.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// The parts this editor shows and writes: Adaptive Mode has a card per part, each with
        /// an editor of its own over the same halves (<see cref="CoolingHalves"/>). The Presets
        /// page edits all.
        /// </summary>
        public TuningParts Parts
        {
            get => _parts;
            set
            {
                _parts = value;
                ApplyPartsVisibility(hasNvidia: HasNvidia);
                ConfigureFrequency();
            }
        }

        private TuningParts _parts = TuningParts.All;

        /// <summary>
        /// Shows the Presets page's switches: the CPU power limits and the frequency window, each
        /// off for the system's own. Adaptive Mode switches its cards instead, and leaves these on.
        /// </summary>
        public bool ShowSectionSwitches
        {
            get => _showSectionSwitches;
            set
            {
                _showSectionSwitches = value;
                Visibility shown = value ? Visibility.Visible : Visibility.Collapsed;
                panelPowerSwitch.Visibility = shown;
                togCpuFrequency.Visibility = shown;
                UpdateSectionSwitches();
            }
        }

        private bool _showSectionSwitches;

        /// <summary>
        /// Whether the values can be changed. Off, they are greyed for reading (Adaptive Mode's
        /// base preset); the cards still open.
        /// </summary>
        public bool Editable
        {
            get => _editable;
            set
            {
                _editable = value;
                ShowEditable();
            }
        }

        private bool _editable = true;
        private bool _gpuPowerSupported = true;

        private void ShowEditable()
        {
            ((UIElement)sdCpuPower.Content).EnableOrGrey(_editable);
            ((UIElement)sdIntelTuning.Content).EnableOrGrey(_editable);
            sdNvidiaBody.EnableOrGrey(_editable && _gpuPowerSupported);
        }

        private bool EditsCpu => _parts.HasFlag(TuningParts.Cpu);

        private bool EditsGpu => _parts.HasFlag(TuningParts.Gpu);

        private bool EditsFrequency => _parts.HasFlag(TuningParts.Frequency);

        /// <summary>The CPU card for this processor and the NVIDIA card, as far as the parts show them.</summary>
        private void ApplyPartsVisibility(bool hasNvidia)
        {
            bool intel = Family.TYPE == Family.ProcessorType.Intel;
            sdCpuPower.Visibility = EditsCpu && !intel ? Visibility.Visible : Visibility.Collapsed;
            sdIntelTuning.Visibility = EditsCpu && intel ? Visibility.Visible : Visibility.Collapsed;
            sdNvidia.Visibility = EditsGpu && hasNvidia ? Visibility.Visible : Visibility.Collapsed;
            _hasNvidia = hasNvidia;
        }

        private bool _hasNvidia = true;

        /// <summary>Whether the NVIDIA card is shown: assumed until <see cref="RefreshAsync"/> looked.</summary>
        public bool HasNvidia => _hasNvidia;

        /// <summary>The TGP slider's value in watts, as it stands.</summary>
        public double GpuTgp => sdNvPower.Value;

        /// <summary>
        /// Whether the shown values are for liquid cooling: the shown half, or for a Default the
        /// cooler's connection. Picks the slider and status limits.
        /// </summary>
        public bool ShowsWaterCooling => _air is not null
            ? _shown == CoolingVariant.Water
            : App.GetService<HydroUIService>()?.IsConnected == true;

        private CustomPreset? ShownHalf => _air is null ? null : _shown == CoolingVariant.Water ? _water : _air;

        /// <summary>Loads both cooling halves for editing and shows <paramref name="shown"/>.</summary>
        /// <param name="defaultsFrom">The category whose Default values a never-saved half shows.</param>
        public void Load(CustomPreset air, CustomPreset water, CoolingVariant shown, PresetCategory defaultsFrom = PresetCategory.Gaming)
        {
            _air = air;
            _water = water;
            _defaultsCategory = defaultsFrom;
            _shown = shown;
            LoadShownValues();
        }

        /// <summary>
        /// Shows a category's Default values: the SKU table's numbers for the cooling now, with
        /// no half to write to.
        /// </summary>
        public void ShowDefaults(PresetCategory category)
        {
            _air = null;
            _water = null;
            _defaultsCategory = category;
            LoadShownValues();
        }

        /// <summary>Switches the shown half, keeping the edits of the one left.</summary>
        public void ShowVariant(CoolingVariant variant)
        {
            if (variant == _shown)
                return;

            WriteShownHalf();
            _shown = variant;
            LoadShownValues();
        }

        /// <summary>
        /// Shows another half's values on the controls as the user's edit: Edited is raised, and
        /// the shown half takes them when it is written.
        /// </summary>
        public void ShowAsEdit(CustomPreset values)
        {
            Quietly(() =>
            {
                showDefaultValues(_defaultsCategory);
                LoadEditor(values);
                ShowTunerProfile(values.GpuTunerProfileId);
                if (ShowCurves)
                    cardCurves.Load(values, _shown);
                updateAllLabels();
                clampSlidersToLimits();
            });
            // The V-F curve is edited in its own window, straight into the half.
            if (EditsGpu && ShownHalf is { } half)
                half.VfCurveOffsets = new Dictionary<int, int>(values.VfCurveOffsets);
            RaiseEdited();
        }

        /// <summary>
        /// Writes the controls into the shown half (the object given to <see cref="Load"/>), and
        /// takes them as the values the summary reports. A Default has no half to write.
        /// </summary>
        public void WriteShownHalf()
        {
            if (ShownHalf is not { } half)
                return;

            WriteEditorTo(half);
            HoldValuesForSummary();
        }

        /// <summary>
        /// Writes the controls into the shown half, then returns copies of both halves. Showing a
        /// Default, both are the values shown.
        /// </summary>
        public (CustomPreset Air, CustomPreset Water) Read()
        {
            WriteShownHalf();
            if (_air is null || _water is null)
            {
                var shown = new CustomPreset();
                WriteEditorTo(shown);
                return (shown, CopyOf(shown));
            }

            return (CopyOf(_air), CopyOf(_water));
        }

        /// <summary>
        /// Platform detection, power limits and gates: which cards this machine shows, the GPU
        /// power gate, who tunes the GPU, and the sliders' limits.
        /// </summary>
        public async Task RefreshAsync()
        {
            await applyPlatformVisibilityAsync().ConfigureAwait(true);
            Quietly(() =>
            {
                applyPowerLimits();
                clampSlidersToLimits();
            });
        }

        /// <summary>
        /// What the status readout shows: the power values last loaded or written, and the Curve
        /// Optimizer and clock offsets as they stand.
        /// </summary>
        public PresetTuningSummary Summarize() => new(
            _profileSustained,
            _profileBoost,
            _profileTjMax,
            _profileIntelPl1,
            _profileIntelPl2,
            CoOffsetSummary(),
            _profileGpuTgp,
            _profileGpuDb,
            _profileGpuDbOffset,
            (VfCurveActive && !_userTouchedCoreSlider) ? "Curve" : $"{sdNvCore.Value:F0}",
            $"{sdNvMem.Value:F0}",
            CpuPowerFromSystem);

        /// <summary>Expands the CPU or GPU card and scrolls it into view, when this machine shows it.</summary>
        public void Reveal(PresetsTuningSection section)
        {
            Wpf.Ui.Controls.CardExpander target = section switch
            {
                PresetsTuningSection.Cpu when Family.TYPE == Family.ProcessorType.Intel => sdIntelTuning,
                PresetsTuningSection.Cpu => sdCpuPower,
                _ => sdNvidia
            };

            if (target.Visibility != Visibility.Visible)
                return;

            target.IsExpanded = true;
            Dispatcher.BeginInvoke(
                () => target.BringIntoView(),
                DispatcherPriority.Loaded);
        }

        /// <summary>
        /// Reads back the GPU's clock offsets as other tools left them (Afterburner, NVCP, etc.).
        /// A shown half keeps its saved offsets unless both are zero.
        /// </summary>
        public void ReadBackGpuClockOffsets()
        {
            if (sdNvidia.Visibility != Visibility.Visible)
                return;

            Quietly(() =>
            {
                if (NvTuning.TryGetClockOffsets(out int coreOff, out int memOff))
                {
                    if (ShownHalf is not { } shown || (shown.GpuCoreOffset == 0 && shown.GpuMemOffset == 0))
                    {
                        sdNvCore.Value = coreOff;
                        sdNvMem.Value = memOff;

                        // A readback is not a touch: it must not drop the half's V-F curve.
                        _userTouchedCoreSlider = false;
                    }
                    DebugLog($"GPU clock offsets read: core={coreOff:+0;-0;0} MHz, mem={memOff:+0;-0;0} MHz");
                }
                else if (ShownHalf is null)
                {
                    // Fallback: only set 0 when no half's values are shown
                    sdNvCore.Value = 0;
                    sdNvMem.Value = 0;
                }
            });
            updateAllLabels();
        }

        /// <summary>
        /// The unlock writes the EC's cTGP offset from its target, so the TGP slider follows that
        /// target: the slider is the owner's model of the EC, and a card that reads 200 W while
        /// the EC runs 225 W is wrong about the machine. Nothing is saved here — a half is only
        /// written by <see cref="WriteShownHalf"/> (the host's Save, Apply and leaving it), and the
        /// summary keeps the preset's own TGP — so a sync never stamps a preset.
        /// </summary>
        public void ShowUnlockTarget(int milliwatts)
        {
            double target = milliwatts / 1000.0;

            Quietly(() =>
            {
                // The unlock takes up to the tier ceiling, which the SKU's own GPU baseline does not
                // offer: a slider capped at the baseline would clamp the target and read as the lie
                // this fixes. 250 W is what the boost path writes, so that is the cap.
                if (sdNvPower.Maximum < target)
                    sdNvPower.Maximum = Math.Min(target, NvTuning.MaxPowerLimitWatts);

                sdNvPower.Value = target;
            });
            updateAllLabels();
        }

        // Diagnostic logging (visible in Serilog log file)
        private static void DebugLog(string message)
        {
            try { Log.Information("[PresetTuningEditor] {Message}", message); } catch { }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            GpuTuner.Changed -= OnGpuTunerChanged;
            GpuTuner.Changed += OnGpuTunerChanged;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => GpuTuner.Changed -= OnGpuTunerChanged;

        /// <summary>Runs <paramref name="change"/> without its control changes counting as edits.</summary>
        private void Quietly(Action change)
        {
            _quiet++;
            try { change(); }
            finally { _quiet--; }
        }

        private void RaiseEdited()
        {
            if (_ready && _quiet == 0)
                Edited?.Invoke(this, EventArgs.Empty);
        }

        #region Shown values

        /// <summary>
        /// Puts the shown half's values on the sliders: the category's Default first, so a half
        /// that was never saved shows those, then the half's own.
        /// </summary>
        private void LoadShownValues()
        {
            Quietly(() =>
            {
                // The slider limits follow the shown cooling (ShowsWaterCooling), so they come first.
                applyPowerLimits();
                showDefaultValues(_defaultsCategory);
                if (ShownHalf is { } half)
                    LoadEditor(half);
                ShowTunerProfile(ShownHalf?.GpuTunerProfileId);
                if (ShowCurves)
                    cardCurves.Load(ShownHalf, _shown);

                updateAllLabels();

                // Clamp slider values to current limits after profile values are set.
                // Handles Power Boost mode changes: if boost is ON and a profile value
                // equals the non-boost max, bump to the boost max.
                clampSlidersToLimits();
            });
        }

        /// <summary>
        /// Shows a category's Default values: the SKU table's numbers for the shown cooling
        /// (hardcoded fallbacks when no SKU matched). A half's editor starts from these.
        /// </summary>
        private void showDefaultValues(PresetCategory category)
        {
            var limits = GetPowerLimits();
            int cpuMax = limits?.CpuPl1Sustained ?? 135;
            var skuProfile = SkuResolver.GetProfile(category.ToString().ToLowerInvariant());

            // When Power boost mode is ON, merge TGP + DB offset into a single TGP value
            // and disable Dynamic Boost (the DB UI controls are hidden in boost mode).
            bool gpuBoostEnabled = Settings.Default.EnablePowerBoostMode;

            if (category == PresetCategory.Office)
            {
                if (skuProfile != null)
                {
                    int tgp = skuProfile.GpuTgp;
                    bool db = skuProfile.DynamicBoost;
                    int dbOffset = skuProfile.DynamicBoostOffset;
                    if (gpuBoostEnabled && db)
                    {
                        tgp += dbOffset;
                        db = false;
                        dbOffset = 0;
                    }
                    setProfileValues(skuProfile.CpuPl1, skuProfile.CpuPl2, 95,
                        tgp, db, dbOffset);
                }
                else
                {
                    setProfileValues(45, 45, 95, 95, false, 0);
                }
                int intelPl1 = skuProfile?.CpuPl1 ?? 25;
                int intelPl2 = skuProfile?.CpuPl2 ?? 35;
                _profileIntelPl1 = intelPl1;
                _profileIntelPl2 = intelPl2;
                sdIntelPl1.Value = intelPl1;
                sdIntelPl2.Value = intelPl2;
            }
            else if (category == PresetCategory.Gaming)
            {
                if (skuProfile != null)
                {
                    int tgp = skuProfile.GpuTgp;
                    bool db = skuProfile.DynamicBoost;
                    int dbOffset = skuProfile.DynamicBoostOffset;
                    if (gpuBoostEnabled && db)
                    {
                        tgp += dbOffset;
                        db = false;
                        dbOffset = 0;
                    }
                    setProfileValues(skuProfile.CpuPl1, skuProfile.CpuPl2, 95,
                        tgp, db, dbOffset);
                }
                else
                {
                    setProfileValues(75, 85, 95, 150, false, 0);
                }
                int intelPl1 = skuProfile?.CpuPl1 ?? 45;
                int intelPl2 = skuProfile?.CpuPl2 ?? 60;
                _profileIntelPl1 = intelPl1;
                _profileIntelPl2 = intelPl2;
                sdIntelPl1.Value = intelPl1;
                sdIntelPl2.Value = intelPl2;
            }
            else
            {
                int gpuTgp = skuProfile?.GpuTgp ?? 150;
                bool db = skuProfile?.DynamicBoost ?? true;
                int dbOffset = skuProfile?.DynamicBoostOffset ?? 25;
                if (gpuBoostEnabled && db)
                {
                    gpuTgp += dbOffset;
                    db = false;
                    dbOffset = 0;
                }

                if (Family.TYPE != Family.ProcessorType.Amd_Apu)
                {
                    _profileIntelPl1 = cpuMax;
                    _profileIntelPl2 = cpuMax;
                    sdIntelPl1.Value = cpuMax;
                    sdIntelPl2.Value = cpuMax;
                }
                setProfileValues(cpuMax, cpuMax, 95, gpuTgp, db, dbOffset);
            }
        }

        private void setProfileValues(int sustained, int boost, int tjMax, int gpuTgp,
            bool gpuDb, int gpuDbOffset, int coCcd0 = 0, int coCcd1 = 0)
        {
            // Store values for status card (independent of slider UI state)
            _profileSustained = sustained;
            _profileBoost = boost;
            _profileTjMax = tjMax;
            _profileCoCcd0 = coCcd0;
            _profileCoCcd1 = coCcd1;
            _profileGpuTgp = gpuTgp;
            _profileGpuDb = gpuDb;
            _profileGpuDbOffset = gpuDbOffset;

            // SMU values
            sdSustained.Value = sustained;
            sdBoost.Value = boost;
            sdTjMax.Value = tjMax;
            frequencyWindow.Show(0, 0); // a Default lifts the floor and the cap

            // Curve Optimizer: a Default runs the stock curve
            sdCoCcd0.Value = coCcd0;
            sdCoCcd1.Value = coCcd1;
            sdCoUnified.Value = 0;
            rbCoSystem.IsChecked = true;
            updateCoVisibility();

            // A Default runs the system's own limits and clocks
            togCpuPower.IsChecked = false;
            togCpuFrequency.IsChecked = false;
            UpdateSectionSwitches();

            // GPU
            sdNvPower.Value = gpuTgp;
            togDynamicBoost.IsChecked = gpuDb;
            sdNvDbOffset.Value = Math.Max(0, gpuDbOffset);
            spNvDbOffset.Visibility = gpuDb ? Visibility.Visible : Visibility.Collapsed;

            // Stock presets own no GPU clock offsets: clearing here keeps the Custom
            // preset's core/mem offsets from leaking into a stock apply.
            sdNvCore.Value = 0;
            sdNvMem.Value = 0;

            // Reset the flag when loading profile values — start fresh.
            _userTouchedCoreSlider = false;

            // Update labels
            updateAllLabels();
        }

        /// <summary>
        /// Puts <paramref name="preset"/> on the controls and the summary, part by part. A part
        /// never edited keeps the category's Default values already shown.
        /// </summary>
        private void LoadEditor(CustomPreset preset)
        {
            togCpuPower.IsChecked = preset.CpuPowerEnabled;
            togCpuFrequency.IsChecked = preset.CpuFrequencyEnabled;
            UpdateSectionSwitches();

            TuningParts edited = preset.ChangedParts;
            if (edited.HasFlag(TuningParts.Frequency))
                frequencyWindow.Load(preset);
            if (edited.HasFlag(TuningParts.Cpu))
                LoadCpu(preset);
            if (edited.HasFlag(TuningParts.Gpu))
                LoadGpu(preset);
        }

        private void LoadCpu(CustomPreset preset)
        {
            sdSustained.Value = preset.CpuSustained;
            sdBoost.Value = preset.CpuBoost;
            sdTjMax.Value = preset.CpuTjMax;
            sdIntelPl1.Value = preset.IntelPl1;
            sdIntelPl2.Value = preset.IntelPl2;
            sdIntelVolt.Value = preset.IntelVolt;
            sdCoCcd0.Value = preset.CpuCoCcd0;
            sdCoCcd1.Value = preset.CpuCoCcd1;
            rbCoSystem.IsChecked = preset.CpuCoMode == CpuCoMode.System;
            rbCoUnified.IsChecked = preset.CpuCoMode == CpuCoMode.Unified;
            rbCoPerCcd.IsChecked = preset.CpuCoMode == CpuCoMode.PerCcd;
            rbCoPerCore.IsChecked = preset.CpuCoMode == CpuCoMode.PerCore;
            _coPerCore = preset.CpuCoPerCore ?? Array.Empty<int>();
            sdCoUnified.Value = preset.CpuCoUnifiedValue;

            // Sync CO visibility after programmatic IsChecked change (events don't fire)
            updateCoVisibility();

            _profileSustained = preset.CpuSustained;
            _profileBoost = preset.CpuBoost;
            _profileTjMax = (int)preset.CpuTjMax;
            _profileCoCcd0 = (int)preset.CpuCoCcd0;
            _profileCoCcd1 = (int)preset.CpuCoCcd1;
            _profileIntelPl1 = preset.IntelPl1;
            _profileIntelPl2 = preset.IntelPl2;
        }

        private void LoadGpu(CustomPreset preset)
        {
            sdNvPower.Value = preset.GpuTgp;
            togDynamicBoost.IsChecked = preset.GpuDynamicBoost;
            sdNvDbOffset.Value = preset.GpuDbOffset;
            spNvDbOffset.Visibility = preset.GpuDynamicBoost ? Visibility.Visible : Visibility.Collapsed;
            sdNvCore.Value = preset.GpuCoreOffset;
            sdNvMem.Value = preset.GpuMemOffset;
            _profileGpuTgp = preset.GpuTgp;
            _profileGpuDb = preset.GpuDynamicBoost;
            _profileGpuDbOffset = preset.GpuDbOffset;

            // The slider values just set are the profile's, not a touch of the core offset.
            _userTouchedCoreSlider = false;
        }

        /// <summary>
        /// Copies the controls into <paramref name="preset"/>. A touched core slider means
        /// the offset replaces the V-F curve, so the curve is dropped.
        /// </summary>
        private void WriteEditorTo(CustomPreset preset)
        {
            if (EditsCpu)
                WriteCpuTo(preset);
            if (EditsFrequency && FrequencyShown)
            {
                frequencyWindow.WriteTo(preset);
                // Without the switches (Adaptive Mode) the card's own switch decides: what shows, runs.
                preset.CpuFrequencyEnabled = !ShowSectionSwitches || togCpuFrequency.IsChecked == true;
            }
            if (EditsGpu)
                WriteGpuTo(preset);

            if (ShowCurves)
                cardCurves.WriteTo(preset);
        }

        private void WriteCpuTo(CustomPreset preset)
        {
            preset.CpuPowerEnabled = !ShowSectionSwitches || togCpuPower.IsChecked == true;
            preset.CpuSustained = sdSustained.Value;
            preset.CpuBoost = sdBoost.Value;
            preset.CpuTjMax = sdTjMax.Value;
            preset.IntelPl1 = sdIntelPl1.Value;
            preset.IntelPl2 = sdIntelPl2.Value;
            preset.IntelVolt = sdIntelVolt.Value;
            preset.CpuCoCcd0 = sdCoCcd0.Value;
            preset.CpuCoCcd1 = sdCoCcd1.Value;
            preset.CpuCoMode = rbCoSystem.IsChecked == true
                ? CpuCoMode.System
                : rbCoUnified.IsChecked == true
                    ? CpuCoMode.Unified
                    : rbCoPerCore.IsChecked == true
                        ? CpuCoMode.PerCore
                        : CpuCoMode.PerCcd;
            preset.CpuCoPerCore = (int[])_coPerCore.Clone();
            preset.CpuCoUnifiedValue = sdCoUnified.Value;
        }

        private void WriteGpuTo(CustomPreset preset)
        {
            preset.GpuTgp = sdNvPower.Value;
            preset.GpuDynamicBoost = togDynamicBoost.IsChecked == true;
            preset.GpuDbOffset = sdNvDbOffset.Value;
            preset.GpuCoreOffset = sdNvCore.Value;
            preset.GpuMemOffset = sdNvMem.Value;

            if (_userTouchedCoreSlider)
                preset.VfCurveOffsets = new Dictionary<int, int>();

            // The picker is only shown, and so only meaningful, while tuning is External.
            if (GpuTuner.IsExternal)
                preset.GpuTunerProfileId = SelectedGpuTunerProfileId();
        }

        /// <summary>The summary reports what was written: take the sliders' values.</summary>
        private void HoldValuesForSummary()
        {
            _profileSustained = sdSustained.Value;
            _profileBoost = sdBoost.Value;
            _profileTjMax = (int)sdTjMax.Value;
            _profileCoCcd0 = (int)sdCoCcd0.Value;
            _profileCoCcd1 = (int)sdCoCcd1.Value;
            _profileIntelPl1 = sdIntelPl1.Value;
            _profileIntelPl2 = sdIntelPl2.Value;
            _profileGpuTgp = sdNvPower.Value;
            _profileGpuDb = togDynamicBoost.IsChecked == true;
            _profileGpuDbOffset = sdNvDbOffset.Value;
        }

        private static CustomPreset CopyOf(CustomPreset preset) =>
            System.Text.Json.JsonSerializer.Deserialize<CustomPreset>(
                System.Text.Json.JsonSerializer.Serialize(preset))!;

        #endregion

        #region Labels and edits

        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (sender == sdNvCore)
                _userTouchedCoreSlider = true;
            updateAllLabels();
            RaiseEdited();
        }

        private void SizeSlider_TouchDown(object sender, TouchEventArgs e)
        {
            e.Handled = true;
        }

        private void togDynamicBoost_Checked(object sender, RoutedEventArgs e)
        {
            spNvDbOffset.Visibility = Visibility.Visible;
            RaiseEdited();
        }

        private void togDynamicBoost_Unchecked(object sender, RoutedEventArgs e)
        {
            spNvDbOffset.Visibility = Visibility.Collapsed;
            sdNvDbOffset.Value = 0;
            updateAllLabels();
            RaiseEdited();
        }

        private void cardCurves_Edited(object? sender, EventArgs e) => RaiseEdited();

        private void cbTunerProfile_SelectionChanged(object sender, SelectionChangedEventArgs e) => RaiseEdited();

        private void updateAllLabels()
        {
            // The XAML's own slider values arrive before every label exists.
            if (!_ready)
                return;

            lblSustained.Text = $"{sdSustained.Value:F0} W";
            lblBoost.Text = $"{sdBoost.Value:F0} W";
            lblTjMax.Text = $"{sdTjMax.Value:F0} °C";

            lblIntelPl1.Text = $"{sdIntelPl1.Value:F0} W";
            lblIntelPl2.Text = $"{sdIntelPl2.Value:F0} W";
            lblIntelVolt.Text = $"{sdIntelVolt.Value:F0} mV";

            lblCoCcd0.Text = $"{sdCoCcd0.Value:+0;-0;0}";
            lblCoCcd1.Text = $"{sdCoCcd1.Value:+0;-0;0}";
            lblCoUnified.Text = $"{sdCoUnified.Value:+0;-0;0}";

            lblNvPower.Text = $"{sdNvPower.Value:F0} W";
            lblNvDbOffset.Text = $"{sdNvDbOffset.Value:F0} W";
            // Show "Curve" only if curve is active AND user hasn't touched the slider.
            // If the user manually changes the slider, the curve is ignored for Apply.
            lblNvCore.Text = (VfCurveActive && !_userTouchedCoreSlider) ? "Curve" : $"{sdNvCore.Value:F0} MHz";
            lblNvMem.Text = $"{sdNvMem.Value:F0} MHz";
        }

        #endregion

        #region Frequency window

        /// <summary>The window shows with its part, while the CPU's clocks are known.</summary>
        private void ConfigureFrequency()
        {
            panelFrequency.Visibility = EditsFrequency && frequencyWindow.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
            tbFrequencyHint.Text = frequencyWindow.Hint;
        }

        private bool FrequencyShown => panelFrequency.Visibility == Visibility.Visible;

        private void frequencyWindow_Edited(object? sender, EventArgs e) => RaiseEdited();

        #endregion

        #region Section switches

        /// <summary>A switched-off section shows its kept values greyed: the system's own run instead.</summary>
        private void UpdateSectionSwitches()
        {
            Switch(panelPowerLimits, togCpuPower);
            Switch(frequencyWindow, togCpuFrequency);

            void Switch(UIElement section, System.Windows.Controls.Primitives.ToggleButton on) =>
                section.EnableOrGrey(!ShowSectionSwitches || on.IsChecked == true);
        }

        private void sectionSwitch_Click(object sender, RoutedEventArgs e)
        {
            UpdateSectionSwitches();
            RaiseEdited();
        }

        /// <summary>Whether the shown CPU power limits are the system's own.</summary>
        private bool CpuPowerFromSystem => ShowSectionSwitches && togCpuPower.IsChecked != true;

        #endregion

        #region Curve Optimizer

        private void rbCoMode_Click(object sender, RoutedEventArgs e)
        {
            // Remembered so a cancelled per-core dialog can put the selection back.
            if (rbCoSystem.IsChecked == true)
                _coModeBeforePerCore = CpuCoMode.System;
            else if (rbCoUnified.IsChecked == true)
                _coModeBeforePerCore = CpuCoMode.Unified;
            else if (rbCoPerCcd.IsChecked == true)
                _coModeBeforePerCore = CpuCoMode.PerCcd;

            updateCoVisibility();
            RaiseEdited();
        }

        private void updateCoVisibility()
        {
            bool system = rbCoSystem.IsChecked == true;
            bool unified = rbCoUnified.IsChecked == true;
            bool perCore = rbCoPerCore.IsChecked == true;
            bool perCcd = !system && !unified && !perCore;

            gridCoSystem.Visibility = system ? Visibility.Visible : Visibility.Collapsed;
            if (system)
                lblCoSystem.Text = CoOffsetSummary();
            gridCustomCoUnifiedSlider.Visibility = unified ? Visibility.Visible : Visibility.Collapsed;
            gridCustomCoCcd0.Visibility = perCcd ? Visibility.Visible : Visibility.Collapsed;
            gridCustomCoCcd1.Visibility = perCcd ? Visibility.Visible : Visibility.Collapsed;
            dividerCoPerCcd.Visibility = perCcd ? Visibility.Visible : Visibility.Collapsed;
            gridCustomCoPerCore.Visibility = perCore ? Visibility.Visible : Visibility.Collapsed;

            // No topology, no per-core map to edit.
            rbCoPerCore.IsEnabled = CoTopology.CoreCount > 0;

            if (perCore)
                updateCoPerCoreSummary();
        }

        private void btnCoPerCore_Click(object sender, RoutedEventArgs e)
        {
            var topology = CoTopology;
            if (topology.CoreCount == 0)
                return;

            var dialog = new Views.Windows.PerCoreCurveOptimizerWindow(topology, CurrentCoMap(), PerCoreSources(topology))
            {
                Owner = Application.Current.MainWindow
            };

            if (dialog.ShowDialog() == true && dialog.Result is not null)
            {
                _coPerCore = dialog.Result.ToArray();
                rbCoPerCore.IsChecked = true;
                updateCoVisibility();
                RaiseEdited();
                return;
            }

            // Cancelled: nothing was tuned, so a mode picked only for the dialog goes back.
            if (_coPerCore.Length == 0)
            {
                rbCoSystem.IsChecked = _coModeBeforePerCore == CpuCoMode.System;
                rbCoUnified.IsChecked = _coModeBeforePerCore == CpuCoMode.Unified;
                rbCoPerCcd.IsChecked = _coModeBeforePerCore == CpuCoMode.PerCcd;
                updateCoVisibility();
            }
        }

        /// <summary>
        /// The saved profile halves set to Per-Core, as the per-core window's "Copy from" list
        /// ("Turbo (Efficient), Water"). The half being edited is left out: its map is the one shown.
        /// </summary>
        private IReadOnlyList<Views.Windows.PerCoreCurveOptimizerWindow.PerCoreSource> PerCoreSources(CpuTopology topology) =>
            PresetProfiles.Catalog.Profiles
                .SelectMany(profile => new[] { CoolingVariant.Air, CoolingVariant.Water }
                    .Select(variant => (Profile: profile, Variant: variant, Half: profile.For(variant))))
                .Where(x => x.Half.CpuCoMode == CpuCoMode.PerCore && !ReferenceEquals(x.Half, ShownHalf))
                .Select(x => new Views.Windows.PerCoreCurveOptimizerWindow.PerCoreSource(
                    $"{PowerProfile.DisplayName(x.Profile.Category, x.Profile.Name)}, {LocalizationService.Get(x.Variant.ToString())}",
                    x.Half.BuildPerCoreMap(topology)))
                .ToList();

        /// <summary>
        /// The per-core map as the user sees it: stored cores win, the rest fall back to
        /// their CCD offset so the dialog never opens on stale zeros.
        /// </summary>
        private int[] CurrentCoMap()
        {
            var topology = CoTopology;
            if (topology.CoreCount == 0)
                return _coPerCore;

            return new CustomPreset
            {
                CpuCoCcd0 = sdCoCcd0.Value,
                CpuCoCcd1 = sdCoCcd1.Value,
                CpuCoPerCore = _coPerCore
            }.BuildPerCoreMap(topology);
        }

        private void updateCoPerCoreSummary()
        {
            var map = CurrentCoMap();
            lblCoPerCore.Text = LocalizationService.Format(
                "{0} cores · {1} set",
                map.Length,
                map.Count(value => value != 0));
        }

        /// <summary>The offset as the status readout says it: one value, a per-core range, or the CCD pair.</summary>
        private string CoOffsetSummary()
        {
            if (rbCoSystem.IsChecked == true)
                return SystemCurve.Describe(SystemCurve.Offsets(CoTopology), CoTopology);

            if (rbCoUnified.IsChecked == true)
                return $"{(int)sdCoUnified.Value:+0;-0;0}";

            if (rbCoPerCore.IsChecked == true)
            {
                var map = CurrentCoMap();
                if (map.Length > 0)
                    return $"{map.Min():+0;-0;0}..{map.Max():+0;-0;0}";
            }

            return $"{_profileCoCcd0:+0;-0;0} | {_profileCoCcd1:+0;-0;0}";
        }

        #endregion

        #region Platform, GPU tuning and power gate

        private async Task applyPlatformVisibilityAsync()
        {
            // Voltage control is AMD-only (Curve Optimizer): hide the CO slider controls when
            // EnableCpuVoltageControl is OFF. Intel has no voltage control at all.
            bool voltageEnabled = CpuVoltageEnabled && Family.TYPE != Family.ProcessorType.Intel;
            coControlsPanel.Visibility = voltageEnabled ? Visibility.Visible : Visibility.Collapsed;

            bool hasNvidia = await DetectNvidiaAsync().ConfigureAwait(true);
            ApplyPartsVisibility(hasNvidia);

            // The card is only as live as the EC's own power table: the cTGP offset is
            // measured from the board base TGP it publishes.
            if (hasNvidia)
                await applyGpuPowerGateAsync().ConfigureAwait(true);

            applyGpuTuningState();
        }

        /// <summary>NVIDIA presence: the GPU inventory, or the NvTuning probe when that finds none.</summary>
        private static async Task<bool> DetectNvidiaAsync()
        {
            if (App.GetService<GpuInventoryService>() is { } inventory)
            {
                try
                {
                    var snapshot = await inventory.GetSnapshotAsync().ConfigureAwait(true);
                    if (snapshot.NvidiaCount > 0)
                        return true;
                }
                catch
                {
                    // Intentional broad catch: GPU inventory may fail for any reason
                    // (driver not loaded, permissions, hardware absent). Fall through
                    // to the NvTuning probe as a secondary detection path.
                }
            }

            return !string.IsNullOrEmpty(NvTuning.GetGpuName());
        }

        /// <summary>
        /// Who tunes the GPU, on the card. App-based shows all of UCU's controls: power,
        /// Dynamic Boost, the clock offsets and the V-F curve. External collapses them to the tool's
        /// profile picker: nothing UCU would write reaches the GPU. The App-based | External
        /// switch shows only when Settings names an external tuner.
        /// </summary>
        private void applyGpuTuningState()
        {
            var choice = GpuTuner.ExternalChoice;
            bool external = GpuTuner.IsExternal;

            GpuTuningRow.Visibility = choice is null ? Visibility.Collapsed : Visibility.Visible;
            rbGpuExternal.IsEnabled = GpuTuner.ExternalAvailable;
            tbGpuTuningCaption.Text = choice is null ? ""
                : GpuTuner.ExternalAvailable ? LocalizationService.Format("External hands the GPU's clocks and power to {0}.", choice.DisplayName)
                : LocalizationService.Format("{0} was not found on this PC.", choice.DisplayName);
            _syncingGpuTuning = true;
            try { (external ? rbGpuExternal : rbGpuAppBased).IsChecked = true; }
            finally { _syncingGpuTuning = false; }

            GpuPowerControlsPanel.Visibility = external ? Visibility.Collapsed : Visibility.Visible;
            ExternalTunerPanel.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
            if (external)
                ShowTunerProfile(ShownHalf?.GpuTunerProfileId);

            GpuClockControlsPanel.Visibility = external ? Visibility.Collapsed : Visibility.Visible;
        }

        private void rbGpuTuning_Checked(object sender, RoutedEventArgs e)
        {
            if (!_syncingGpuTuning)
                GpuTuner.UseExternal(sender == rbGpuExternal);
        }

        /// <summary>
        /// The option moved (here or in Settings): the card follows. Nothing is written here -
        /// the picker is refilled from the shown half, so writing first would put an unfilled
        /// picker over the half's tuner choice.
        /// </summary>
        private void OnGpuTunerChanged(object? sender, EventArgs e) => Dispatcher.Invoke(applyGpuTuningState);

        /// <summary>Shows the external tuner's profiles with <paramref name="profileId"/> selected.</summary>
        private void ShowTunerProfile(string? profileId)
        {
            if (GpuTuner.External is not { } tuner)
                return;

            tbTunerProfileLabel.Text = LocalizationService.Format("{0} profile", tuner.DisplayName);
            Quietly(() => GpuTunerProfilePicker.Fill(cbTunerProfile, tuner, profileId, "None"));
        }

        private string? SelectedGpuTunerProfileId() => GpuTunerProfilePicker.SelectedId(cbTunerProfile);

        /// <summary>
        /// Gates the GPU tuning card on the engine's answer: a cTGP offset is measured against
        /// the board's own base TGP (ECSpec), so without that table a request would be written
        /// from a guess. The card stays visible and readable with the reason either way - a
        /// control that disappears cannot explain itself. An unanswered read is unsupported.
        /// </summary>
        private async Task applyGpuPowerGateAsync()
        {
            UCU.Contracts.GpuPowerInfoDto? info = null;
            try
            {
                if (RyzenAdj_To_UCU.EcService is { } ec)
                {
                    info = await ec.GetGpuPowerInfoAsync().ConfigureAwait(true);
                }
            }
            catch (Exception ex)
            {
                DebugLog($"GPU power info unavailable: {ex.Message}");
            }

            bool supported = info?.Supported == true;
            _gpuPowerSupported = supported;
            ShowEditable();
            tbGpuPowerReason.Visibility = supported ? Visibility.Collapsed : Visibility.Visible;

            if (supported)
            {
                return;
            }

            // Expanded as well as visible: the inert sliders and the reason are read together.
            sdNvidia.IsExpanded = true;
            tbGpuPowerReason.Text = LocalizationService.Get("GPU power control is not available on this machine.")
                + " " + ReasonLine(string.IsNullOrWhiteSpace(info?.Reason)
                    ? LocalizationService.Get("The engine service is not available, so the current state could not be read.")
                    : info!.Reason);
        }

        private static string ReasonLine(string? reason) =>
            string.IsNullOrWhiteSpace(reason) ? string.Empty : LocalizationService.Format("Reason: {0}", reason);

        #endregion

        #region Power limits

        /// <summary>
        /// Returns the resolved SKU power limits for the shown cooling, or null if no SKU matched.
        /// Falls back to hardcoded limits if SKU resolution failed.
        /// </summary>
        public SkuPowerLimitsCooling? GetPowerLimits()
        {
            bool hydro = ShowsWaterCooling;
            var limits = SkuResolver.GetPowerLimits(hydro);
            if (limits != null)
                return limits;

            // Fallback: hardcoded limits for known hardware
            if (Family.TYPE == Family.ProcessorType.Amd_Apu)
            {
                // AMD Ryzen 9 9955HX/3D
                return new SkuPowerLimitsCooling
                {
                    CpuPl1Sustained = hydro ? 160 : 130,
                    CpuPl2Boost = hydro ? 160 : 135,
                    GpuTgpBaseline = 150,
                    GpuTgpWithDb = 175,
                    CombinedCpuGpu = hydro ? 280 : 240,
                    DynamicBoostMax = 25
                };
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                // Intel Core Ultra 9 275HX
                return new SkuPowerLimitsCooling
                {
                    CpuPl1Sustained = hydro ? 200 : 160,
                    CpuPl2Boost = hydro ? 200 : 200,
                    GpuTgpBaseline = 150,
                    GpuTgpWithDb = 175,
                    CombinedCpuGpu = hydro ? 280 : 240,
                    DynamicBoostMax = 25
                };
            }

            return null;
        }

        /// <summary>
        /// Updates a slider Maximum and adjusts the value if the range changed.
        /// If the max shrinks and the value exceeds it, clamps down.
        /// If the max grows and the value was at the old max, bumps to the new max.
        /// </summary>
        private static void applySliderMaxChange(Slider slider, double newMax)
        {
            double oldMax = slider.Maximum;
            double value = slider.Value;

            slider.Maximum = newMax;

            if (value > newMax)
            {
                slider.Value = newMax;
            }
            else if (newMax > oldMax && value >= oldMax)
            {
                slider.Value = newMax;
            }
        }

        private void applyPowerLimits()
        {
            var limits = GetPowerLimits();
            if (limits == null)
                return;

            var pl = limits;
            bool powerBoostMode = Settings.Default.EnablePowerBoostMode;

            // When Power boost mode is ON, raise the slider cap to the water-cooling limits
            // (same limits that Hydro UI connection would unlock), instead of the EC maximum.
            // AMD: 160W/160W, Intel: 255W/255W.
            int boostPl1 = Family.TYPE == Family.ProcessorType.Amd_Apu ? 160 : 255;
            int boostPl2 = Family.TYPE == Family.ProcessorType.Amd_Apu ? 160 : 255;

            if (Family.TYPE == Family.ProcessorType.Amd_Apu)
            {
                applySliderMaxChange(sdSustained, powerBoostMode ? boostPl1 : pl.CpuPl1Sustained);
                applySliderMaxChange(sdBoost, powerBoostMode ? boostPl2 : pl.CpuPl2Boost);
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                applySliderMaxChange(sdIntelPl1, powerBoostMode ? boostPl1 : pl.CpuPl1Sustained);
                applySliderMaxChange(sdIntelPl2, powerBoostMode ? boostPl2 : pl.CpuPl2Boost);
            }

            SetGpuSliderLimits(pl.GpuTgpBaseline);

            // Dynamic Boost offset — max is the DB max from SKU config
            sdNvDbOffset.Maximum = pl.DynamicBoostMax;
        }

        /// <summary>
        /// Clamps slider values to current limits after profile loading.
        /// If the slider max grew (Power Boost enabled) and the value was at the old max,
        /// bumps it to the new max so the label and thumb stay in sync.
        /// </summary>
        private void clampSlidersToLimits()
        {
            var limits = GetPowerLimits();
            if (limits == null)
                return;

            var pl = limits;
            bool powerBoostMode = Settings.Default.EnablePowerBoostMode;

            // CPU sliders
            int boostPl1 = Family.TYPE == Family.ProcessorType.Amd_Apu ? 160 : 255;
            int boostPl2 = Family.TYPE == Family.ProcessorType.Amd_Apu ? 160 : 255;

            if (Family.TYPE == Family.ProcessorType.Amd_Apu)
            {
                int effectiveMax = powerBoostMode ? boostPl1 : pl.CpuPl1Sustained;
                if (sdSustained.Value > effectiveMax) sdSustained.Value = effectiveMax;
                if (powerBoostMode && sdSustained.Value == pl.CpuPl1Sustained) sdSustained.Value = boostPl1;

                effectiveMax = powerBoostMode ? boostPl2 : pl.CpuPl2Boost;
                if (sdBoost.Value > effectiveMax) sdBoost.Value = effectiveMax;
                if (powerBoostMode && sdBoost.Value == pl.CpuPl2Boost) sdBoost.Value = boostPl2;
            }
            else if (Family.TYPE == Family.ProcessorType.Intel)
            {
                int effectiveMax = powerBoostMode ? boostPl1 : pl.CpuPl1Sustained;
                if (sdIntelPl1.Value > effectiveMax) sdIntelPl1.Value = effectiveMax;
                if (powerBoostMode && sdIntelPl1.Value == pl.CpuPl1Sustained) sdIntelPl1.Value = boostPl1;

                effectiveMax = powerBoostMode ? boostPl2 : pl.CpuPl2Boost;
                if (sdIntelPl2.Value > effectiveMax) sdIntelPl2.Value = effectiveMax;
                if (powerBoostMode && sdIntelPl2.Value == pl.CpuPl2Boost) sdIntelPl2.Value = boostPl2;
            }

            // GPU TGP slider — clamp to current max.
            if (sdNvPower.Value > sdNvPower.Maximum)
            {
                sdNvPower.Value = sdNvPower.Maximum;
            }
        }

        private void SetGpuSliderLimits(int fallbackMax)
        {
            string gpuName = NvTuning.GetGpuName() ?? string.Empty;
            bool boostEnabled = Settings.Default.EnablePowerBoostMode;
            (int min, int max) = gpuName.ToLowerInvariant() switch
            {
                var n when n.Contains("rtx 5090") => (95, boostEnabled ? 250 : 150),
                var n when n.Contains("rtx 5080") => (80, boostEnabled ? 250 : 150),
                var n when n.Contains("rtx 5070") => (60, boostEnabled ? 250 : 115),
                _ => (50, fallbackMax)
            };

            // The ceiling the boost path writes is 225 W (250 W minus Dynamic Boost's 25 W):
            // a slider that offers more writes an offset the EC ignores.
            sdNvPower.Minimum = min;
            sdNvPower.Maximum = Math.Min(max, NvTuning.MaxPowerLimitWatts);
            max = (int)sdNvPower.Maximum;

            // Clamp current value to new range if above max.
            // The upward bump (max grows, value was at old max) is handled
            // separately in clampSlidersToLimits() which runs after profile loading.
            if (sdNvPower.Value > max) sdNvPower.Value = max;
            if (sdNvPower.Value < min) sdNvPower.Value = min;

            // Hide Dynamic Boost controls when Power boost mode is ON
            DynamicBoostPanel.Visibility = boostEnabled ? Visibility.Collapsed : Visibility.Visible;
        }

        #endregion

        #region V-F Curve Editor (popup window)

        /// <summary> True when the shown half has V-F curve offsets. </summary>
        private bool VfCurveActive => ShownHalf?.VfCurveOffsets.Count > 0;

        private void btnVfCurve_Click(object sender, RoutedEventArgs e)
        {
            // Only one curve editor window at a time — bring existing to front.
            // Note: _vfEditorWindow is set to null in the Closed handler, so null check is sufficient.
            if (_vfEditorWindow != null)
            {
                _vfEditorWindow.Activate();
                return;
            }

            if (ShownHalf is not { } half)
                return;

            // The editor saves into the half it was opened on, even if the editor moves on.
            Dictionary<int, int>? offsets = half.VfCurveOffsets.Count > 0
                ? new Dictionary<int, int>(half.VfCurveOffsets)
                : null;

            // Open non-modal curve editor window — user can interact with both windows.
            _vfEditorWindow = new Views.Windows.VfCurveEditorWindow(offsets, saved =>
            {
                half.VfCurveOffsets = saved;
                VfCurveSaved?.Invoke(this, EventArgs.Empty);
            });
            _vfEditorWindow.Owner = Application.Current.MainWindow;
            _vfEditorWindow.Closed += (_, _) => _vfEditorWindow = null;
            _vfEditorWindow.CurveChanged += (_, _) =>
                {
                    _userTouchedCoreSlider = false; // User went back to curve — reclaim from slider
                    updateAllLabels();
                    RaiseEdited();
                };
            _vfEditorWindow.Show();
        }

        #endregion
    }
}
