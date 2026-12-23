using System.Management;

namespace UCU.Hardware.Devices
{
    /// <summary>
    /// The codes the laptop's firmware raises on its own (hotkeys, mode changes), behind a
    /// seam: tests raise them by hand.
    /// </summary>
    public interface IFirmwareEvents
    {
        /// <summary>
        /// Calls <paramref name="raised"/> with every code until the result is disposed.
        /// Throws when the firmware's event provider is not there (yet).
        /// </summary>
        IDisposable Listen(Action<uint> raised);
    }

    /// <summary>The OEM ACPI provider's <c>AcpiTest_EventULong</c> events in <c>root\WMI</c>.</summary>
    public sealed class AcpiFirmwareEvents : IFirmwareEvents
    {
        /// <summary>The power-mode state was written by software.</summary>
        public const uint ModeStateWritten = 168;

        public IDisposable Listen(Action<uint> raised)
        {
            var watcher = new ManagementEventWatcher(@"root\WMI", "SELECT * FROM AcpiTest_EventULong");
            try
            {
                watcher.EventArrived += (_, arrived) =>
                {
                    using ManagementBaseObject evt = arrived.NewEvent;
                    raised(Convert.ToUInt32(evt["ULong"]));
                };
                watcher.Start();
                return new Subscription(watcher);
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }

        private sealed class Subscription : IDisposable
        {
            private readonly ManagementEventWatcher _watcher;

            public Subscription(ManagementEventWatcher watcher) => _watcher = watcher;

            public void Dispose()
            {
                _watcher.Stop();
                _watcher.Dispose();
            }
        }
    }
}
