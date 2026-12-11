using System.Threading;
using System.Threading.Tasks;
using UCU.Contracts.Capabilities;
using Uniwill_Control_Utility.Properties;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The owner's USB-C power priority: what a USB-C charger serves first, the battery's
    /// charging or the system's power draw (bit 7 of EC 0x07CC). Until the owner picks one
    /// the firmware's bit is never written. Once picked, it is sent at startup, after a
    /// resume and after every charger change, as both Linux drivers restore it.
    /// </summary>
    internal static class UsbCPowerPrioritySettings
    {
        public const int FirmwareChoice = -1;
        public const int Charging = 0;
        public const int Performance = 1;

        /// <summary>The saved choice; anything off the list (a hand-edited file) is the firmware's.</summary>
        public static int Current => Settings.Default.UsbCPowerPriority is Charging or Performance
            ? Settings.Default.UsbCPowerPriority
            : FirmwareChoice;

        public static void Save(int choice)
        {
            Settings.Default.UsbCPowerPriority = choice;
            Settings.Default.Save();
        }

        /// <summary>Sends the saved choice; with none, nothing is written.</summary>
        public static Task ApplyAsync(IBatteryCapability battery, CancellationToken cancellationToken = default) =>
            Current == FirmwareChoice
                ? Task.CompletedTask
                : battery.SetUsbCPerformancePriorityAsync(Current == Performance, cancellationToken);
    }
}
