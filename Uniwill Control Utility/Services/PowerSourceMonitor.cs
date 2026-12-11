using System;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Win32;
using Serilog;
using UCU.Contracts.Capabilities;
using UCU.Core.Power;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>What started a power-source reading.</summary>
    public enum PowerSourceTrigger
    {
        /// <summary>Windows' StatusChange: the line, and battery percentage changes too.</summary>
        Windows,

        /// <summary>The EC's charger event: a charger was attached, pulled or renegotiated.</summary>
        Charger,
    }

    /// <summary>One reading of the power source, handed to every listener.</summary>
    public sealed record PowerSourceChange(
        PowerSourceTicket Ticket,
        PowerSourceKind? Previous,
        PowerSourceTrigger Trigger)
    {
        /// <summary>True when the source differs from the previous reading.</summary>
        public bool IsNewSource => Previous != Ticket.Source;

        /// <summary>True when the line moved between battery and a charger.</summary>
        public bool IsLineEdge => Previous is { } previous && (previous != PowerSourceKind.Battery) != Ticket.OnAc;
    }

    /// <summary>
    /// The one listener for power-source changes. Windows reports the line (battery or AC)
    /// but not which charger, so a swap between the barrel adapter and USB-C can pass
    /// unseen; the EC raises its charger event (WMI <c>AcpiTest_EventULong</c>) for both.
    /// Each trigger reads the source, records it in <see cref="PowerSource.Changes"/> and
    /// raises <see cref="Changed"/>. No polling: every reading follows an event.
    /// </summary>
    public sealed class PowerSourceMonitor : IHostedService, IDisposable
    {
        // The EC's charger events, from the 2026-12-10 plug runs: 0xAB on attach and
        // detach (the Linux driver's UNIWILL_OSD_DC_ADAPTER_CHANGED), 0xA8 when a USB-C
        // charger leaves. 0xC7 floods while a contract settles and is not a trigger.
        private const uint ChargerChangedEvent = 0xAB;
        private const uint UsbCChargerLeftEvent = 0xA8;

        // A USB-C contract flickers for seconds after a swap (0x07CC between 0x92 and
        // 0x80). A change between the two chargers is read again after this delay, and
        // the second reading decides.
        private static readonly TimeSpan ChargerSwapSettle = TimeSpan.FromMilliseconds(1500);

        private readonly IBatteryCapability _battery;
        private ManagementEventWatcher? _ecEvents;

        public PowerSourceMonitor(IBatteryCapability battery) => _battery = battery;

        /// <summary>Raised after every reading, on a pool thread.</summary>
        public event EventHandler<PowerSourceChange>? Changed;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _ecEvents = StartEcEvents();
            _ = ReadFirstAsync();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            StopEcEvents();
            return Task.CompletedTask;
        }

        public void Dispose() => StopAsync(CancellationToken.None).GetAwaiter().GetResult();

        /// <summary>
        /// The source as it reads now. The line decides battery (a kernel read, instant);
        /// on line power the EC tells the barrel adapter from USB-C, and an engine that
        /// cannot answer leaves it the adapter, as before USB-C was told apart.
        /// </summary>
        public async Task<PowerSourceKind> ReadAsync()
        {
            if (PowerSource.IsOnBattery())
                return PowerSourceKind.Battery;

            try
            {
                return await _battery.GetPowerSourceAsync().ConfigureAwait(false) == PowerSourceKind.UsbC
                    ? PowerSourceKind.UsbC
                    : PowerSourceKind.Ac;
            }
            catch (Exception ex)
            {
                Log.Debug("[Power] charger type unreadable, treating line power as AC: {Message}", ex.Message);
                return PowerSourceKind.Ac;
            }
        }

        /// <summary>
        /// The source at startup, so the first change has one to compare with and the
        /// Automations page knows the charger before any event. A change that arrived
        /// meanwhile has the newer reading and wins.
        /// </summary>
        private async Task ReadFirstAsync()
        {
            try
            {
                PowerSourceKind source = await ReadAsync().ConfigureAwait(false);
                if (PowerSource.Changes.Current is null)
                    PowerSource.Changes.Observe(source);
            }
            catch (Exception ex)
            {
                Log.Debug("[Power] first power-source reading failed: {Message}", ex.Message);
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
                _ = ReactAsync(PowerSourceTrigger.Windows);
        }

        private void OnEcEvent(object sender, EventArrivedEventArgs e)
        {
            uint code = Convert.ToUInt32(e.NewEvent["ULong"]);
            if (code is ChargerChangedEvent or UsbCChargerLeftEvent)
                _ = ReactAsync(PowerSourceTrigger.Charger);
        }

        private async Task ReactAsync(PowerSourceTrigger trigger)
        {
            try
            {
                PowerSourceKind? previous = PowerSource.Changes.Current?.Source;
                PowerSourceKind source = await ReadAsync().ConfigureAwait(false);

                if (IsChargerSwap(previous, source))
                {
                    await Task.Delay(ChargerSwapSettle).ConfigureAwait(false);
                    source = await ReadAsync().ConfigureAwait(false);
                    previous = PowerSource.Changes.Current?.Source;
                }

                PowerSourceTicket ticket = PowerSource.Changes.Observe(source);
                if (previous != source)
                    Log.Information("[Power] source: {Previous} -> {Source} ({Trigger})", previous?.ToString() ?? "unknown", source, trigger);

                Changed?.Invoke(this, new PowerSourceChange(ticket, previous, trigger));

                if (trigger == PowerSourceTrigger.Charger)
                    await ReapplyUsbCPowerPriorityAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[Power] power-source reading failed");
            }
        }

        /// <summary>
        /// The owner's USB-C power priority after a charger change, as the TUXEDO driver does on
        /// the same event: the EC may not keep it across one. Nothing is written without a choice.
        /// </summary>
        private async Task ReapplyUsbCPowerPriorityAsync()
        {
            try
            {
                await UsbCPowerPrioritySettings.ApplyAsync(_battery).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Debug("[Power] USB-C power priority re-apply failed: {Message}", ex.Message);
            }
        }

        /// <summary>A move between the two chargers, the case whose contract needs to settle.</summary>
        private static bool IsChargerSwap(PowerSourceKind? previous, PowerSourceKind source) =>
            previous is { } p && p != source && p != PowerSourceKind.Battery && source != PowerSourceKind.Battery;

        private ManagementEventWatcher? StartEcEvents()
        {
            try
            {
                var watcher = new ManagementEventWatcher(
                    new ManagementScope(@"root\wmi"),
                    new WqlEventQuery("SELECT * FROM AcpiTest_EventULong"));
                watcher.EventArrived += OnEcEvent;
                watcher.Start();
                return watcher;
            }
            catch (Exception ex)
            {
                // Not a Uniwill EC, or WMI refused: Windows' line events still arrive, so the
                // adapter/USB-C swap goes unseen until the next line change.
                Log.Information("[Power] EC charger events unavailable: {Message}", ex.Message);
                return null;
            }
        }

        private void StopEcEvents()
        {
            if (_ecEvents is not { } watcher)
                return;

            _ecEvents = null;
            try
            {
                watcher.EventArrived -= OnEcEvent;
                watcher.Stop();
            }
            catch (Exception ex)
            {
                Log.Debug("[Power] stopping EC charger events: {Message}", ex.Message);
            }
            watcher.Dispose();
        }
    }
}
