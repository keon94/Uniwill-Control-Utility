using System.Threading.Tasks;
using Serilog;
using UCU.Core.Power;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The power source as every power-source handler reads it, and the one sequencer they
    /// share. The AC/DC automation (MainWindow) and the watcher hub's preset re-apply both
    /// react to the same change; sharing one <see cref="PowerSourceSequencer"/> is what
    /// lets a newer change stop the older one's late steps in both.
    /// </summary>
    internal static class PowerSource
    {
        /// <summary>The power-source changes, in order. See <see cref="PowerSourceSequencer"/>.</summary>
        public static PowerSourceSequencer Changes { get; } = new();

        /// <summary>
        /// The line as Windows reports it right now (GetSystemPowerStatus, a kernel read with
        /// no device query, so it is safe on the change path). Offline is battery; Online and
        /// Unknown count as AC, as the AC/DC automation always has.
        /// </summary>
        public static bool IsOnBattery() =>
            System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
                == System.Windows.Forms.PowerLineStatus.Offline;

        /// <summary>The source of the newest change; before the first, the line (line power reads as the adapter).</summary>
        public static PowerSourceKind LastKnown() =>
            Changes.Current?.Source ?? (IsOnBattery() ? PowerSourceKind.Battery : PowerSourceKind.Ac);

        /// <summary>
        /// The source as it reads now: battery, the barrel adapter or USB-C. Without the
        /// monitor (a test host) only the line is known, and line power reads as the adapter.
        /// </summary>
        public static Task<PowerSourceKind> ReadAsync() =>
            App.GetService<PowerSourceMonitor>()?.ReadAsync()
            ?? Task.FromResult(IsOnBattery() ? PowerSourceKind.Battery : PowerSourceKind.Ac);

        /// <summary>
        /// True while <paramref name="change"/> is still the newest power-source change and
        /// the line, read again now, still reports its state. Call it right before each step
        /// with a lasting effect; a false answer is logged with the step it stopped.
        /// </summary>
        public static bool StillHolds(PowerSourceTicket change, string step)
        {
            if (change.Holds(liveOnAc: !IsOnBattery()))
                return true;

            Log.Information("[Power] {Step} for {State} skipped: {Reason}",
                step,
                change.Source,
                change.IsCurrent
                    ? "the line no longer reports that state; the change it is moving to owns the step"
                    : "a newer power-source change superseded it");
            return false;
        }
    }
}
