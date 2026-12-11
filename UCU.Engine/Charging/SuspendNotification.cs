using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace UCU.Engine.Charging
{
    /// <summary>
    /// Calls back when Windows is about to sleep. The host's UseWindowsService does not
    /// surface power events (see EcSupervisionService), so this registers a callback with
    /// the power manager directly, which works in a service without a window.
    /// </summary>
    internal sealed class SuspendNotification : IDisposable
    {
        private const uint DeviceNotifyCallback = 2;
        private const uint PbtApmSuspend = 4;

        // Held for the registration's lifetime: the power manager calls it from native code.
        private readonly DeviceNotifyCallbackRoutine _callback;
        private IntPtr _handle;

        private SuspendNotification(Action onSuspend)
        {
            _callback = (_, type, _) =>
            {
                if (type == PbtApmSuspend)
                    onSuspend();
                return 0;
            };
        }

        /// <summary>Registers, or logs and returns null where the power manager refuses.</summary>
        public static SuspendNotification? TryRegister(Action onSuspend, ILogger log)
        {
            var notification = new SuspendNotification(onSuspend);
            var parameters = new DeviceNotifySubscribeParameters { Callback = notification._callback };
            uint status = PowerRegisterSuspendResumeNotification(DeviceNotifyCallback, ref parameters, out notification._handle);
            if (status == 0)
                return notification;

            log.LogWarning("[ChargeLimit] suspend notification unavailable (error {Status}); the limit is parked only on stop", status);
            return null;
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero)
                return;

            PowerUnregisterSuspendResumeNotification(_handle);
            _handle = IntPtr.Zero;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint DeviceNotifyCallbackRoutine(IntPtr context, uint type, IntPtr setting);

        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceNotifySubscribeParameters
        {
            public DeviceNotifyCallbackRoutine Callback;
            public IntPtr Context;
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerRegisterSuspendResumeNotification(
            uint flags, ref DeviceNotifySubscribeParameters recipient, out IntPtr registrationHandle);

        [DllImport("powrprof.dll")]
        private static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registrationHandle);
    }
}
