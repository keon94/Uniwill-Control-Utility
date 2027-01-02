using Serilog;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using OpenChassis.Properties;
using OpenChassis.Services;

namespace OpenChassis.Views.Controls
{
    /// <summary>
    /// Extra GPU power: raises the GPU's power ceiling at driver level, and sets the rail currents
    /// that go with it. A machine-wide setting of OpenChassis' own tuning, so no preset carries it. The
    /// preset editor shows it among the App-based settings (<see cref="PresetTuningEditor.ShowGpuUnlock"/>).
    /// </summary>
    public partial class GpuUnlockCard : UserControl
    {
        public GpuUnlockCard() => InitializeComponent();

        /// <summary>The TGP of the preset being edited, in watts, which an unlock aims at; null for a Default.</summary>
        internal Func<double?>? PresetTgp { get; set; }

        /// <summary>Raised when an unlock put the EC on its target, in milliwatts.</summary>
        internal event Action<int>? UnlockedAt;

        /// <summary>Raised after every read and change of <see cref="State"/>.</summary>
        internal event EventHandler? StateChanged;

        /// <summary>The engine's last answer; null while it gave none.</summary>
        internal OpenChassis.Contracts.GpuRomOverrideStateDto? State => _romOverride;

        // Diagnostic logging (visible in Serilog log file)
        private static void DebugLog(string message)
        {
            try { Log.Information("[GpuUnlock] {Message}", message); } catch { }
        }

        #region Power ceiling override

        // The state comes from the engine: the display-driver key is HKLM and the
        // adapter restart is a LocalSystem act. Nothing here writes hardware directly.
        private OpenChassis.Contracts.Capabilities.IGpuTuningCapability? _gpuTuning;
        private OpenChassis.Contracts.GpuRomOverrideStateDto? _romOverride;
        private bool _romOverrideBusy;
        private string? _romOverrideError;

        // True while the renderer reflects the saved acknowledgement into the checkbox, so the
        // change handler does not save what it just loaded.
        private bool _reflectingRomConsent;


        // The rail currents are a separate, live NVAPI write: their own read, their own
        // apply, their own failure line. Nothing here restarts the GPU.
        private OpenChassis.Contracts.GpuRailLimitsDto? _railLimits;
        private bool _railLimitsBusy;
        private string? _railLimitsError;
        private string? _railLimitsNote;
        private bool _railBinding;

        // The stock rails, the UI's own copy of what the engine ships
        // (RomOverrideLayout.Stock*MilliAmps in OpenChassis.Hardware, which this project does not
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

        /// <summary>
        /// Reads the state again. The host calls it on every navigation and after a preset
        /// applied, which may have moved the EC's GPU ceiling.
        /// </summary>
        public async Task RefreshRomOverrideAsync()
        {
            _gpuTuning ??= App.GetService<OpenChassis.Contracts.Capabilities.IGpuTuningCapability>();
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
            OpenChassis.Contracts.GpuRomOverrideStateDto? state = _romOverride;
            bool busy = _romOverrideBusy;

            // What the user can do follows the last read taken outside a hush window: inside one
            // the read can answer Uncertain, which counts as unlockable, and the actions would
            // flash enabled and back (field, v0.9.14: an apply briefly enabled Unlock).
            _settledRomState = GpuUnlockVerdict.Settled(
                _settledRomState, state?.State, _postApplyVerifying || _budgetRepairing);

            bool unlocked = _settledRomState == OpenChassis.Contracts.GpuRomOverrideStates.Unlocked;
            bool uncertain = _settledRomState == OpenChassis.Contracts.GpuRomOverrideStates.Uncertain;
            bool blocked = _settledRomState == OpenChassis.Contracts.GpuRomOverrideStates.Unsupported;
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

            bool unlockEnabled = !busy && canUnlock && consent;
            bool restoreEnabled = !busy && (unlocked || uncertain);

            btnRomUnlock.IsEnabled = unlockEnabled;
            btnRomUnlock.Opacity = unlockEnabled ? 1.0 : 0.5;
            btnRomRestore.IsEnabled = restoreEnabled;
            btnRomRestore.Opacity = restoreEnabled ? 1.0 : 0.5;

            // The statement is what gates the actions beside it, so it is one row: the checkbox
            // on the left, the unlock pair on the right.
            bool statement = canUnlock || unlocked || uncertain;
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
            // when it changed.
            string? line = busy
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

            // The rails' reads and their one write path follow this same state, and so does the
            // host's status row.
            RenderRailLimits();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private static string RomReasonLine(string? reason) =>
            string.IsNullOrWhiteSpace(reason) ? string.Empty : LocalizationService.Format("Reason: {0}", reason);

        private static string WithReason(string text, string? reason) =>
            string.IsNullOrWhiteSpace(reason) ? text : text + "\n" + RomReasonLine(reason);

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

            bool unlocked = _romOverride.State == OpenChassis.Contracts.GpuRomOverrideStates.Unlocked;
            bool uncertain = _romOverride.State == OpenChassis.Contracts.GpuRomOverrideStates.Uncertain;

            // The buttons are already gated visually; re-check so a stale frame cannot
            // fire an act the card was showing as unavailable.
            if (restore
                ? !(unlocked || uncertain || _romOverride.Enabled)
                : chkRomConsent.IsChecked != true)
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
                OpenChassis.Contracts.Capabilities.IGpuTuningCapability tuning = _gpuTuning;

                // The unlock aims at the TGP the preset would apply: a profile's slider
                // is the owner's intention, while a Default hands its TGP to the
                // firmware, so the engine's measured target stands there. The engine accepts
                // the stock ceiling up to its tier ceiling, so 200 W is a target too — below
                // the stock ceiling the preset carries none and the old target stands.
                int? targetTgp = PresetTgp?.Invoke() is double tgp
                    ? GpuUnlockVerdict.UnlockTarget((int)Math.Round(tgp * 1000))
                    : null;

                _romOverride = await GpuDeviceRestartGuard.RunAsync(
                    App.GetService<IHardwareMonitoringService>(),
                    () => tuning.SetRomOverrideAsync(!restore, targetTgp)).ConfigureAwait(true);
                DebugLog($"GPU ROM override: asked {(!restore ? "unlock" : "restore")}, engine answered {_romOverride.State}");

                // The EC now runs at the target, so the slider is moved onto it — on a real
                // apply only: a restore leaves the preset's TGP standing, as a preset apply
                // leaves the unlock's target standing.
                if (!restore && targetTgp is int target
                    && _romOverride.State == OpenChassis.Contracts.GpuRomOverrideStates.Unlocked)
                {
                    UnlockedAt?.Invoke(target);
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
            if (!restore && _romOverride?.State == OpenChassis.Contracts.GpuRomOverrideStates.Unlocked)
                BeginPostApplyVerify();
        }

        #endregion

        #region Rail current limits

        /// <summary>
        /// The sliders' read: the current each rail carries and the policy range the driver
        /// bounds it by. Read separately from the override state because a refusal here must
        /// disable three controls, not a whole card.
        /// </summary>
        private async Task RefreshRailLimitsAsync()
        {
            _gpuTuning ??= App.GetService<OpenChassis.Contracts.Capabilities.IGpuTuningCapability>();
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
            bool applied = _romOverride?.State == OpenChassis.Contracts.GpuRomOverrideStates.Unlocked
                           || _romOverride?.State == OpenChassis.Contracts.GpuRomOverrideStates.Uncertain;

            OpenChassis.Contracts.GpuRailLimitsDto? rails = _railLimits;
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
            OpenChassis.Contracts.GpuRailLimitsDto? rails = _railLimits;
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

        internal static string Amps(int? milliAmps, int decimals) => milliAmps is int value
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
                OpenChassis.Contracts.GpuRailLimitsDto answer = await _gpuTuning.SetRailLimitsAsync(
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

            // The host's status row reads the rails from the override state, so it follows a
            // successful write. A failure keeps its own line, which that read would clear.
            if (_railLimitsError == null)
                await RefreshRomOverrideAsync().ConfigureAwait(true);
        }

        #endregion
    }
}
