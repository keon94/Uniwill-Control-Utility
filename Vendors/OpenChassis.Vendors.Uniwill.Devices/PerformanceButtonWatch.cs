using System.Management;
using Serilog;

namespace OpenChassis.Vendors.Uniwill.Devices
{
    /// <summary>
    /// Presses of the Performance button. The EC's ACPI WMI provider raises an event for each,
    /// but only while manual control is armed (0x0741 bit 0): without it the firmware takes the
    /// press itself, walks its own modes and says nothing. So OpenChassis keeps it armed.
    /// </summary>
    internal sealed class PerformanceButtonWatch : IDisposable
    {
        private const string Namespace = @"root\WMI";
        private const string Query = "SELECT * FROM AcpiTest_EventULong";

        /// <summary>Other codes tell of something else: 168 a mode that was written, 240 the keyboard's brightness.</summary>
        private const uint PressCode = 176;

        /// <summary>A double-tap counts once.</summary>
        private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);

        private readonly ManagementEventWatcher _watcher = new(Namespace, Query);
        private readonly Action _pressed;
        private DateTime _lastPress = DateTime.MinValue;

        private PerformanceButtonWatch(Action pressed)
        {
            _pressed = pressed;
            _watcher.EventArrived += OnEventArrived;
            _watcher.Start();
        }

        /// <summary>Null when this firmware has no such events.</summary>
        public static PerformanceButtonWatch? Start(Action pressed)
        {
            try
            {
                return new PerformanceButtonWatch(pressed);
            }
            catch (ManagementException ex)
            {
                Log.Warning("[PerformanceButton] this firmware raises no events for it: {Message}", ex.Message);
                return null;
            }
        }

        public void Dispose()
        {
            _watcher.EventArrived -= OnEventArrived;
            _watcher.Dispose(); // ends the subscription too
        }

        private void OnEventArrived(object sender, EventArrivedEventArgs arrived)
        {
            using ManagementBaseObject raised = arrived.NewEvent;
            uint code = Convert.ToUInt32(raised.GetPropertyValue("ULong"));
            if (code != PressCode)
            {
                Log.Debug("[PerformanceButton] event {Code} is not a press", code);
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (now - _lastPress < Debounce)
                return;

            _lastPress = now;
            Log.Information("[PerformanceButton] pressed");
            _pressed();
        }
    }
}
