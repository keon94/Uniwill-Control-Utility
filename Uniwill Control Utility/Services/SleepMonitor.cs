using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Serilog;
using UCU.Core.Power;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The one listener for sleep and wake. It registers with Windows for the notices:
    /// <c>SystemEvents.PowerModeChanged</c> does not, and then a laptop with Modern Standby
    /// reports hibernation only, so the preset was lost on every ordinary wake (2027-01-01).
    /// </summary>
    public sealed class SleepMonitor : IHostedService, IDisposable
    {
        private const uint DeviceNotifyCallback = 2;

        private readonly SleepTracker _tracker = new();
        private readonly NoticeCallback _callback; // kept here: Windows holds only the pointer
        private nint _registration;

        public SleepMonitor() => _callback = OnNotice;

        /// <summary>Raised before the computer sleeps, which waits for the handlers.</summary>
        public event EventHandler? Suspending;

        /// <summary>Raised once per wake, on a pool thread.</summary>
        public event EventHandler? Resumed;

        /// <summary>The computer went back to sleep, or has not woken yet.</summary>
        public bool IsAsleep => _tracker.IsAsleep;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            var recipient = new NoticeRecipient { Callback = Marshal.GetFunctionPointerForDelegate(_callback) };
            uint error = PowerRegisterSuspendResumeNotification(DeviceNotifyCallback, in recipient, out _registration);
            if (error != 0)
                Log.Error("[Sleep] Windows refused the registration (error {Error}); the preset will not return after sleep", error);

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            nint registration = Interlocked.Exchange(ref _registration, 0);
            if (registration != 0)
                _ = PowerUnregisterSuspendResumeNotification(registration);

            return Task.CompletedTask;
        }

        public void Dispose() => StopAsync(CancellationToken.None).GetAwaiter().GetResult();

        private uint OnNotice(nint context, uint notice, nint setting)
        {
            SleepChange change = _tracker.Observe(notice);
            Log.Information("[Sleep] Windows notice 0x{Notice:X}: {Change}", notice, change);

            if (change == SleepChange.Suspending)
                Raise(Suspending);
            else if (change == SleepChange.Resumed)
                _ = Task.Run(() => Raise(Resumed));

            return 0;
        }

        private void Raise(EventHandler? handlers)
        {
            try
            {
                handlers?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[Sleep] a sleep or wake handler failed");
            }
        }

        private delegate uint NoticeCallback(nint context, uint notice, nint setting);

        /// <summary>DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct NoticeRecipient
        {
            public nint Callback;
            public nint Context;
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerRegisterSuspendResumeNotification(
            uint flags, in NoticeRecipient recipient, out nint registration);

        [DllImport("powrprof.dll")]
        private static extern uint PowerUnregisterSuspendResumeNotification(nint registration);
    }
}
