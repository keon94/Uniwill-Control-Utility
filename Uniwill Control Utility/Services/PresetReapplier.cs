using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Serilog;
using UCU.Core.Supervision;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services.Cooling;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Re-applies the selected preset when something it was applied under has changed:
    /// <list type="bullet">
    /// <item>A liquid cooler was attached or detached, so the profile's other cooling half
    /// applies. It waits for the link to hold for <see cref="CoolerSettle"/>, so a link that
    /// drops and comes back applies nothing.</item>
    /// <item>The GPU driver reset (a TDR). The reset drops the GPU's clock and V-F tuning,
    /// whether UCU or an external GPU tuner set it. Windows logs each reset in the System log; the apply
    /// waits <see cref="GpuResetSettle"/> for the driver to recover.</item>
    /// </list>
    /// Both requests go through the <see cref="PresetArbiter"/>, so they queue behind a
    /// user's apply and yield to Adaptive Mode, unless a game's own preset is what runs.
    /// </summary>
    internal sealed class PresetReapplier : IHostedService, IDisposable
    {
        internal static readonly TimeSpan CoolerSettle = TimeSpan.FromSeconds(5);
        internal static readonly TimeSpan GpuResetSettle = TimeSpan.FromSeconds(20);

        /// <summary>
        /// NVIDIA's driver reset and recovery events (nvlddmkm 13, 14, 153) and Windows'
        /// "display driver stopped responding and has recovered" (Display 4101).
        /// </summary>
        private const string GpuResetQuery =
            "*[System[Provider[@Name='nvlddmkm' or @Name='Display'] and " +
            "(EventID=13 or EventID=14 or EventID=153 or EventID=4101)]]";

        private readonly IReadOnlyList<ILiquidCooler> _coolers;
        private readonly Func<PresetIntentSource, Task> _reapply;
        private readonly Func<CoolingVariant?> _lastAppliedVariant;
        private readonly TimeSpan _coolerSettle;
        private readonly ITimer _coolerSettled;
        private readonly ITimer _gpuSettled;
        private readonly TaskCompletionSource _startupChecked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private EventLogWatcher? _gpuResets;

        /// <summary>
        /// Completes when the first comparison after the start is over, with its re-apply if there
        /// was one: from then on the preset runs the half that fits the cooler found at startup.
        /// </summary>
        public Task StartupChecked => _startupChecked.Task;

        public PresetReapplier(IEnumerable<ILiquidCooler> coolers, PresetArbiter arbiter)
            : this(coolers, source => ReapplySelection(arbiter, source),
                   () => PresetProfileApplier.LastAppliedVariant, CoolerSettle)
        {
        }

        /// <summary>Test seam: the re-apply action, the last applied half, the settle time and the clock.</summary>
        internal PresetReapplier(
            IEnumerable<ILiquidCooler> coolers,
            Func<PresetIntentSource, Task> reapply,
            Func<CoolingVariant?> lastAppliedVariant,
            TimeSpan coolerSettle,
            TimeProvider? time = null)
        {
            _coolers = coolers.ToList();
            _reapply = reapply;
            _lastAppliedVariant = lastAppliedVariant;
            _coolerSettle = coolerSettle;
            time ??= TimeProvider.System;
            _coolerSettled = time.CreateTimer(_ => _ = OnCoolerSettledAsync(),
                null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _gpuSettled = time.CreateTimer(_ => _ = RunAsync(PresetIntentSource.GpuDriverReset),
                null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            foreach (ILiquidCooler cooler in _coolers)
                cooler.AttachedChanged += OnCoolerAttachedChanged;

            // The coolers auto-connect during startup, before the host starts this service,
            // so a link that came up already raised its event unheard. Compare once now, as
            // if it had just changed: the startup restore may have applied the other half.
            OnCoolerAttachedChanged(this, EventArgs.Empty);

            WatchGpuResets();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Dispose();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            foreach (ILiquidCooler cooler in _coolers)
                cooler.AttachedChanged -= OnCoolerAttachedChanged;

            _gpuResets?.Dispose();
            _gpuResets = null;
            _coolerSettled.Dispose();
            _gpuSettled.Dispose();
        }

        /// <summary>Restarts the settle wait: only the state the link settles in counts.</summary>
        private void OnCoolerAttachedChanged(object? sender, EventArgs e) =>
            _coolerSettled.Change(_coolerSettle, Timeout.InfiniteTimeSpan);

        private async Task OnCoolerSettledAsync()
        {
            try
            {
                await ReapplyIfCoolingChangedAsync().ConfigureAwait(false);
            }
            finally
            {
                _startupChecked.TrySetResult();
            }
        }

        private Task ReapplyIfCoolingChangedAsync()
        {
            CoolingVariant now = LiquidCoolers.VariantFor(_coolers);

            // Nothing applied yet: the startup restore will pick the half itself.
            if (_lastAppliedVariant() is not { } applied || applied == now)
                return Task.CompletedTask;

            Log.Information("[Presets] Cooling changed from {Applied} to {Now}; re-applying the preset", applied, now);
            return RunAsync(PresetIntentSource.CoolerChanged);
        }

        private void WatchGpuResets()
        {
            try
            {
                _gpuResets = new EventLogWatcher(new EventLogQuery("System", PathType.LogName, GpuResetQuery));
                _gpuResets.EventRecordWritten += OnGpuReset;
                _gpuResets.Enabled = true;
            }
            catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "[Presets] Cannot watch for GPU driver resets; the preset will not be re-applied after one");
                _gpuResets?.Dispose();
                _gpuResets = null;
            }
        }

        private void OnGpuReset(object? sender, EventRecordWrittenEventArgs e)
        {
            if (e.EventRecord is null)
                return;

            using (e.EventRecord)
                Log.Information("[Presets] GPU driver reset ({Provider} {Id}); re-applying the preset in {Seconds:0} s",
                    e.EventRecord.ProviderName, e.EventRecord.Id, GpuResetSettle.TotalSeconds);

            _gpuSettled.Change(GpuResetSettle, Timeout.InfiniteTimeSpan);
        }

        private async Task RunAsync(PresetIntentSource source)
        {
            try
            {
                await _reapply(source).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A failed re-apply leaves the machine where it was; it must not take the app down.
                Log.Warning(ex, "[Presets] Re-applying the preset after {Source} failed", source);
            }
        }

        /// <summary>Applies the running preset again.</summary>
        internal static Task ReapplySelection(PresetArbiter arbiter, PresetIntentSource source)
        {
            string profile = PresetProfiles.RunningKey;
            return string.IsNullOrEmpty(profile)
                ? Task.CompletedTask
                : arbiter.RequestAsync(AdaptiveGame.SourceFor(source), profile);
        }
    }
}
