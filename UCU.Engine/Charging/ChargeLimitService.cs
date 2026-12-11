using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UCU.Engine.Charging
{
    /// <summary>
    /// Runs <see cref="ChargeLimitController"/> on power events, never on a timer: each 1 %
    /// the battery gains or loses, a charger plugged or unplugged and a resume wake it to
    /// re-check, and before a sleep or a stop it parks the EC in the mode that never charges
    /// past the limit, because nothing watches the battery then.
    /// </summary>
    internal sealed class ChargeLimitService : BackgroundService
    {
        private readonly ChargeLimitController _controller;
        private readonly ILogger<ChargeLimitService> _log;

        // Power callbacks only signal; the EC work runs on this service's loop, one at a time.
        // Starts signalled: check once at startup.
        private readonly SemaphoreSlim _wake = new(1);
        private PowerNotifications? _power;

        public ChargeLimitService(ChargeLimitController controller, ILogger<ChargeLimitService> log)
        {
            _controller = controller;
            _log = log;
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            Run("stop", _controller.Park);
            _power?.Dispose();
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Suspend parks inline: the machine sleeps as soon as the callback returns.
            _power = PowerNotifications.Register(
                onSuspend: () => Run("suspend", _controller.Park),
                onChange: () => _wake.Release(),
                _log);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _wake.WaitAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                // Events that arrived meanwhile are answered by this one check.
                while (_wake.Wait(0)) { }

                Run("power event", _controller.Enforce);
            }
        }

        private void Run(string reason, Action<string> step)
        {
            try
            {
                step(reason);
            }
            catch (Exception ex)
            {
                // The next event tries again; an EC hiccup must not stop the service.
                _log.LogWarning(ex, "[ChargeLimit] {Reason} failed", reason);
            }
        }
    }
}
