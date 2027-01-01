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
        private CancellationTokenSource _awake = new();

        public SleepMonitor() => _callback = OnNotice;

        /// <summary>Raised before the computer sleeps, which waits for the handlers.</summary>
        public event EventHandler? Suspending;

        /// <summary>
        /// Raised once per wake, on a pool thread. The token is cancelled when the computer sleeps
        /// again: Windows can wake it for a moment, and work begun then belongs to the next wake.
        /// </summary>
        public event EventHandler<CancellationToken>? Resumed;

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
            Handle(notice);
            return 0;
        }

        internal void Handle(uint notice)
        {
            SleepChange change = _tracker.Observe(notice);
            Log.Information("[Sleep] Windows notice 0x{Notice:X}: {Change}", notice, change);

            if (change == SleepChange.Suspending)
            {
                _awake.Cancel();
                Raise(() => Suspending?.Invoke(this, EventArgs.Empty));
            }
            else if (change == SleepChange.Resumed)
            {
                _awake = new CancellationTokenSource();
                CancellationToken sleptAgain = _awake.Token;
                _ = Task.Run(() => Raise(() => Resumed?.Invoke(this, sleptAgain)));
            }
        }

        private static void Raise(Action handlers)
        {
            try
            {
                handlers();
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
