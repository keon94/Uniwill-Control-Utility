using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UCU.Hardware.Devices;

namespace UCU.Engine
{
    /// <summary>
    /// Listens for the firmware's events from engine start, so the first power-mode write of a
    /// boot is already heard. WMI or the ACPI provider can come up after the engine, so the
    /// subscription is retried for a while. Without it <see cref="GpuPowerSettle"/> still
    /// works, on its grace period.
    /// </summary>
    public sealed class FirmwareEventListener : BackgroundService
    {
        private const int Attempts = 12;
        private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(5);

        private readonly IFirmwareEvents _events;
        private readonly GpuPowerSettle _settle;
        private readonly ILogger<FirmwareEventListener> _log;

        public FirmwareEventListener(IFirmwareEvents events, GpuPowerSettle settle, ILogger<FirmwareEventListener> log)
        {
            _events = events;
            _settle = settle;
            _log = log;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                using IDisposable? subscription = await SubscribeAsync(stoppingToken).ConfigureAwait(false);
                if (subscription is not null)
                    await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // the engine is stopping
            }
        }

        private async Task<IDisposable?> SubscribeAsync(CancellationToken stoppingToken)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    IDisposable subscription = _events.Listen(_settle.NoteFirmwareEvent);
                    _log.LogInformation("listening for firmware events (attempt {Attempt})", attempt);
                    return subscription;
                }
                catch (Exception ex) when (attempt < Attempts)
                {
                    _log.LogDebug("firmware events not available yet: {Message}", ex.Message);
                }
                catch (Exception ex)
                {
                    _log.LogWarning("firmware events unavailable, mode changes are timed instead: {Message}", ex.Message);
                    return null;
                }

                await Task.Delay(RetryEvery, stoppingToken).ConfigureAwait(false);
            }
        }
    }
}
