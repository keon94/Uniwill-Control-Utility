using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Win32;
using Serilog;
using UCU.Core.Power;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>One reading of the power source, handed to every listener.</summary>
    public sealed record PowerSourceChange(PowerSourceTicket Ticket, PowerSourceKind? Previous)
    {
        /// <summary>True when the line moved between battery and a charger.</summary>
        public bool IsLineEdge => Previous is { } previous && previous != Ticket.Source;
    }

    /// <summary>
    /// The one listener for power-source changes. Each Windows StatusChange (the line, and
    /// battery percentage changes too) reads the source, records it in
    /// <see cref="PowerSource.Changes"/> and raises <see cref="Changed"/>. No polling: every
    /// reading follows an event.
    /// </summary>
    public sealed class PowerSourceMonitor : IHostedService, IDisposable
    {
        /// <summary>Raised after every reading, on a pool thread.</summary>
        public event EventHandler<PowerSourceChange>? Changed;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            // The source at startup, so the first change has one to compare with. A change
            // that arrived meanwhile has the newer reading and wins.
            if (PowerSource.Changes.Current is null)
                PowerSource.Changes.Observe(PowerSource.Read());
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            return Task.CompletedTask;
        }

        public void Dispose() => StopAsync(CancellationToken.None).GetAwaiter().GetResult();

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
                _ = Task.Run(React);
        }

        private void React()
        {
            try
            {
                PowerSourceKind? previous = PowerSource.Changes.Current?.Source;
                PowerSourceKind source = PowerSource.Read();
                PowerSourceTicket ticket = PowerSource.Changes.Observe(source);
                if (previous != source)
                    Log.Information("[Power] source: {Previous} -> {Source}", previous?.ToString() ?? "unknown", source);

                Changed?.Invoke(this, new PowerSourceChange(ticket, previous));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[Power] power-source reading failed");
            }
        }
    }
}
