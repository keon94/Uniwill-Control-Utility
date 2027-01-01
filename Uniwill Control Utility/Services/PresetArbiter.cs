using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Uniwill_Control_Utility.Properties;
using UCU.Core.Supervision;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The single execution pipeline for preset power-mode intents (OpenRevo's
    /// power-arbiter pattern, ported to UCU's shape).
    ///
    /// Before this service existed, five writers applied presets independently —
    /// the startup restore, the resume handler, the tray menu, the Q-key button
    /// service and the AC/battery automations — and the automations raced the
    /// startup restore inside the first seconds of boot (Windows raises
    /// PowerModeChanged/StatusChange while the WMI battery probe settles). The
    /// arbiter serializes every intent on one gate and rules on it with the pure
    /// <see cref="PresetArbiterPolicy"/>: boot-grace suppression of automatic
    /// edges, Adaptive-Mode ownership, duplicate debounce. A user click is never
    /// dropped; it only queues.
    ///
    /// The engine stays preset-illiterate by design (its verbs are EC semantics;
    /// preset application composes app-side: the RyzenAdj interpreter, V-F curves,
    /// fan settings, EC stock-mode assertion), so the arbiter is app-side too —
    /// it is the app's one point where "which profile, from whom, right now"
    /// is decided.
    ///
    /// Direct-apply paths that cannot route through the pipeline (the Presets
    /// page's slot-aware apply, Adaptive Mode's engine) keep the arbiter's
    /// bookkeeping honest through <see cref="RecordApply"/>.
    /// </summary>
    public sealed class PresetArbiter
    {
        private readonly Func<string, string?, Task> _apply;
        private readonly Func<bool> _isAdaptiveRunning;
        private readonly Action<string> _persistSelection;
        private readonly Func<DateTime> _clock;

        private readonly DateTime _startedUtc;
        private readonly SemaphoreSlim _gate = new(1, 1);

        // Touched under _gate; RecordApply is a bookkeeping write, not an apply,
        // so it only needs a memory barrier (volatile-style via lock-free store
        // of the pair below).
        private string? _lastAppliedProfile;
        private DateTime _lastAppliedUtc;

        /// <summary>Production wiring: apply through the full preset pipeline,
        /// persist the selection to user settings, ask whether a game replaces the
        /// preset.</summary>
        public PresetArbiter()
            : this(
                (profile, display) => PresetProfileApplier.ApplyProfileAsync(
                    profile, display ?? PresetProfileApplier.DisplayName(profile)),
                () => AdaptiveGame.ReplacesPreset,
                profile =>
                {
                    Settings.Default.presetProfile = profile;
                    Settings.Default.Save();
                })
        {
        }

        /// <summary>Test seam: injected applier, Adaptive flag, persistence sink
        /// and clock so the pipeline is unit-testable without settings or hardware.</summary>
        public PresetArbiter(
            Func<string, string?, Task> apply,
            Func<bool> isAdaptiveRunning,
            Action<string> persistSelection,
            Func<DateTime>? clock = null)
        {
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
            _isAdaptiveRunning = isAdaptiveRunning ?? throw new ArgumentNullException(nameof(isAdaptiveRunning));
            _persistSelection = persistSelection ?? throw new ArgumentNullException(nameof(persistSelection));
            _clock = clock ?? (() => DateTime.UtcNow);
            _startedUtc = _clock();
        }

        /// <summary>
        /// Routes an intent through the arbiter. Returns once the apply has run
        /// (or the intent was suppressed) — callers that show toasts on success
        /// check <see cref="PresetArbiterResult.Applied"/> first.
        ///
        /// <paramref name="superseded"/> is the token of the power-source change that asked
        /// (<see cref="UCU.Core.Power.PowerSourceTicket.Token"/>) or of the wake; other sources pass none.
        /// Cancelled before the intent reaches the gate, the intent is dropped. Cancelled
        /// while the apply runs, the apply finishes (a half-written preset would be worse)
        /// but is not remembered for the debounce, so the newer change's preset is never
        /// mistaken for a duplicate of it.
        /// </summary>
        public Task<PresetArbiterResult> RequestAsync(
            PresetIntentSource source, string profile, CancellationToken superseded = default) =>
            RequestAsync(source, () => profile, superseded);

        /// <summary>
        /// For a re-apply of whatever preset runs: <paramref name="currentProfile"/> is asked when
        /// the intent's turn comes, not when it queues. A resume that read the key first put the
        /// battery preset back over the AC one it had waited for (2026-12-31).
        /// </summary>
        public async Task<PresetArbiterResult> RequestAsync(
            PresetIntentSource source, Func<string> currentProfile, CancellationToken superseded = default)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                string profile = currentProfile();
                if (string.IsNullOrWhiteSpace(profile))
                    return new PresetArbiterResult(false, PresetArbiterAction.SuppressDuplicate, "empty profile");

                DateTime now = _clock();
                var decision = PresetArbiterPolicy.Evaluate(
                    source,
                    profile,
                    uptime: now - _startedUtc,
                    adaptiveRunning: _isAdaptiveRunning(),
                    lastAppliedProfile: _lastAppliedProfile,
                    sinceLastApplied: _lastAppliedProfile is null
                        ? (TimeSpan?)null
                        : now - _lastAppliedUtc,
                    superseded: superseded.IsCancellationRequested);

                if (decision.Action != PresetArbiterAction.Apply)
                {
                    Log.Information("[Arbiter] Preset intent {Source}:'{Profile}' suppressed — {Reason}",
                        source, profile, decision.Reason);

                    // Chosen during a game: the preset to come back to when it ends.
                    if (decision.Action == PresetArbiterAction.SuppressAdaptiveRunning && PresetArbiterPolicy.ShouldPersistSelection(source))
                        PersistSelection(profile);
                    return new PresetArbiterResult(false, decision.Action, decision.Reason);
                }

                try
                {
                    await _apply(profile, null).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // Keep the last-applied state at the PREVIOUS truth: a failed
                    // apply did not move the machine, and the debounce must not
                    // suppress a retry of the same profile.
                    Log.Error(ex, "[Arbiter] Preset intent {Source}:'{Profile}' failed to apply", source, profile);
                    return new PresetArbiterResult(false, PresetArbiterAction.Apply, $"apply failed: {ex.Message}");
                }

                if (superseded.IsCancellationRequested)
                {
                    // The charger moved while this apply ran. The applier may have written
                    // a safer state than the profile (the battery clamp with the stock
                    // curve), so this apply vouches for nothing the debounce could lean on.
                    _lastAppliedProfile = null;
                    Log.Information("[Arbiter] Preset intent {Source}:'{Profile}' raced a newer power change or a sleep; not remembered for the debounce",
                        source, profile);
                }
                else
                {
                    _lastAppliedProfile = profile;
                    _lastAppliedUtc = _clock();
                }

                if (PresetArbiterPolicy.ShouldPersistSelection(source))
                    PersistSelection(profile);

                Log.Information("[Arbiter] Preset intent {Source}:'{Profile}' applied", source, profile);
                return new PresetArbiterResult(true, PresetArbiterAction.Apply, "applied");
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Best effort: settings corruption self-heal covers a bad file.</summary>
        private void PersistSelection(string profile)
        {
            try
            {
                _persistSelection(profile);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[Arbiter] Failed to persist selection '{Profile}'", profile);
            }
        }

        /// <summary>
        /// Bookkeeping for applies that ran outside the pipeline (the Presets
        /// page's slot-aware apply, Adaptive's engine, the tray's custom-slot
        /// legacy path, the startup custom restore). It keeps the debounce state
        /// honest so a pipeline intent arriving moments after a direct apply of
        /// the same profile is recognized as a duplicate. Persists nothing — the
        /// direct paths persist on their own.
        /// </summary>
        public void RecordApply(PresetIntentSource source, string profile)
        {
            if (string.IsNullOrWhiteSpace(profile))
                return;

            _lastAppliedProfile = profile;
            _lastAppliedUtc = _clock();
            Log.Debug("[Arbiter] Recorded direct apply {Source}:'{Profile}'", source, profile);
        }

        /// <summary>The last profile the arbiter (or a recorded direct apply)
        /// moved the machine to; null when nothing has been applied yet.</summary>
        public string? LastAppliedProfile => _lastAppliedProfile;
    }

    /// <summary>Outcome of one arbiter request: did the machine move, and under
    /// which policy rule?</summary>
    public readonly record struct PresetArbiterResult(
        bool Applied,
        PresetArbiterAction Action,
        string Reason)
    {
        /// <summary>The preset was saved as the user's own and applies when the running game ends.</summary>
        public bool WaitsForGame => Action == PresetArbiterAction.SuppressAdaptiveRunning;
    }
}
