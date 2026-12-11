using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace UCU.Engine.Charging
{
    /// <summary>
    /// The power events the charge limit follows, from the power manager's callbacks (they
    /// work in a service without a window; the host's UseWindowsService surfaces none, see
    /// EcSupervisionService):
    /// <list type="bullet">
    /// <item>the battery percentage changed (each 1 %), or the charger was plugged or
    /// unplugged, or the machine resumed: <c>onChange</c>;</item>
    /// <item>the machine is about to sleep: <c>onSuspend</c>, run before the call returns.</item>
    /// </list>
    /// Registering for a power setting delivers its current value at once, so
    /// <c>onChange</c> also fires right after <see cref="Register"/>.
    /// </summary>
    internal sealed class PowerNotifications : IDisposable
    {
        private const uint DeviceNotifyCallback = 2;
        private const uint PbtApmSuspend = 0x0004;
        private const uint PbtApmResumeAutomatic = 0x0012;
        private const uint PbtPowerSettingChange = 0x8013;

        private static readonly Guid BatteryPercentageRemaining = new("A7AD8041-B45A-4CAE-87A3-EECBB468A9E1");
        private static readonly Guid AcDcPowerSource = new("5D3E9A59-E9D5-4B00-A6BD-FF34FF516548");

        // Held for the registrations' lifetime: the power manager calls it from native code.
        private readonly DeviceNotifyCallbackRoutine _callback;
        private readonly List<IntPtr> _settingRegistrations = new();
        private IntPtr _suspendRegistration;

        private PowerNotifications(Action onSuspend, Action onChange)
        {
            _callback = (_, type, _) =>
            {
                if (type == PbtApmSuspend)
                    onSuspend();
                else if (type is PbtPowerSettingChange or PbtApmResumeAutomatic)
                    onChange();
                return 0;
            };
        }

        /// <summary>Registers every event it can; one the power manager refuses is logged and skipped.</summary>
        public static PowerNotifications Register(Action onSuspend, Action onChange, ILogger log)
        {
            var notifications = new PowerNotifications(onSuspend, onChange);
            var recipient = new DeviceNotifySubscribeParameters { Callback = notifications._callback };

            uint status = PowerRegisterSuspendResumeNotification(DeviceNotifyCallback, ref recipient, out notifications._suspendRegistration);
            if (status != 0)
                log.LogWarning("[ChargeLimit] suspend/resume events unavailable (error {Status}): the limit is parked only on stop", status);

            notifications.RegisterSetting(BatteryPercentageRemaining, "battery percentage", ref recipient, log);
            notifications.RegisterSetting(AcDcPowerSource, "power source", ref recipient, log);
            return notifications;
        }

        public void Dispose()
        {
            foreach (IntPtr registration in _settingRegistrations)
                PowerSettingUnregisterNotification(registration);
            _settingRegistrations.Clear();

            if (_suspendRegistration != IntPtr.Zero)
            {
                PowerUnregisterSuspendResumeNotification(_suspendRegistration);
                _suspendRegistration = IntPtr.Zero;
            }
        }

        private void RegisterSetting(Guid setting, string name, ref DeviceNotifySubscribeParameters recipient, ILogger log)
        {
            uint status = PowerSettingRegisterNotification(ref setting, DeviceNotifyCallback, ref recipient, out IntPtr registration);
            if (status == 0)
                _settingRegistrations.Add(registration);
            else
                log.LogWarning("[ChargeLimit] {Event} events unavailable (error {Status})", name, status);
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

        [DllImport("powrprof.dll")]
        private static extern uint PowerSettingRegisterNotification(
            ref Guid settingGuid, uint flags, ref DeviceNotifySubscribeParameters recipient, out IntPtr registrationHandle);

        [DllImport("powrprof.dll")]
        private static extern uint PowerSettingUnregisterNotification(IntPtr registrationHandle);
    }
}
