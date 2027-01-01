using System;
using System.Threading.Tasks;
using UCU.Contracts.Capabilities;

namespace Uniwill_Control_Utility.Services
{
    public enum LaptopGpu
    {
        /// <summary>The NVIDIA GPU.</summary>
        Dedicated,

        /// <summary>The processor's own, which usually drives the laptop's screen.</summary>
        Integrated,
    }

    /// <summary>
    /// Restarts a GPU by hand, to free it from a state its driver does not leave by itself, such as
    /// a power limit stuck low or a corrupted picture. The restart drops the GPU's tuning, so the
    /// running preset is applied again after.
    /// </summary>
    internal sealed class GpuReset
    {
        private readonly IDeviceCapability _devices;
        private readonly IHardwareMonitoringService? _monitoring;
        private readonly Func<Task> _withdrawTuning;
        private readonly Func<Task> _reapply;
        private bool _running;

        public GpuReset(IDeviceCapability devices, IHardwareMonitoringService monitoring, PresetReapplier presets)
            : this(devices, monitoring, GpuTuner.WithdrawApplyAsync, presets.ReapplyAfterGpuResetAsync)
        {
        }

        /// <summary>Test seam: what runs before and after the restart.</summary>
        internal GpuReset(IDeviceCapability devices, IHardwareMonitoringService? monitoring, Func<Task> withdrawTuning, Func<Task> reapply)
        {
            _devices = devices;
            _monitoring = monitoring;
            _withdrawTuning = withdrawTuning;
            _reapply = reapply;
        }

        /// <summary>The GPU is there and on. One that reports an error counts: the restart may free it.</summary>
        public async Task<bool> IsAvailableAsync(LaptopGpu gpu)
        {
            var state = gpu == LaptopGpu.Dedicated ? _devices.GetDgpuStateAsync() : _devices.GetIgpuStateAsync();
            return await state.ConfigureAwait(false) is { Present: true, Status: not "Disable" };
        }

        /// <summary>
        /// Throws when the GPU does not come back; no preset is applied then. One reset runs at a
        /// time: false when another still does. Call it on the UI thread.
        /// </summary>
        /// <param name="restarted">Called once the GPU is back, before the preset is applied.</param>
        public async Task<bool> RunAsync(LaptopGpu gpu, Action restarted)
        {
            if (_running)
                return false;

            _running = true;
            try
            {
                await _withdrawTuning().ConfigureAwait(true); // a tuner must not write while a GPU goes away
                await GpuDeviceRestartGuard.RunAsync(_monitoring,
                    () => gpu == LaptopGpu.Dedicated ? _devices.RestartDgpuAsync() : _devices.RestartIgpuAsync()).ConfigureAwait(true);
                restarted();
                await _reapply().ConfigureAwait(true);
                return true;
            }
            finally
            {
                _running = false;
            }
        }
    }
}