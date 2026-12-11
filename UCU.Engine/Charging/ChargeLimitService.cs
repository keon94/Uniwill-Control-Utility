using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UCU.Engine.Charging
{
    /// <summary>
    /// Runs <see cref="ChargeLimitController"/>: every <see cref="Tick"/> it follows the
    /// charge level, and before a sleep or a stop it parks the EC in the mode that never
    /// charges past the limit, because nothing watches the battery then.
    /// </summary>
    internal sealed class ChargeLimitService : BackgroundService
    {
        /// <summary>A laptop charges about 1 % a minute at most, so the limit overshoots by under 1 %.</summary>
        internal static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);

        private readonly ChargeLimitController _controller;
        private readonly ILogger<ChargeLimitService> _log;
        private SuspendNotification? _suspend;

        public ChargeLimitService(ChargeLimitController controller, ILogger<ChargeLimitService> log)
        {
            _controller = controller;
            _log = log;
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            Run("stop", _controller.Park);
            _suspend?.Dispose();
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _suspend = SuspendNotification.TryRegister(() => Run("suspend", _controller.Park), _log);

            while (!stoppingToken.IsCancellationRequested)
            {
                Run("tick", _controller.Enforce);
                try
                {
                    await Task.Delay(Tick, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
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
                // The next tick tries again; an EC hiccup must not stop the service.
                _log.LogWarning(ex, "[ChargeLimit] {Reason} failed", reason);
            }
        }
    }
}
