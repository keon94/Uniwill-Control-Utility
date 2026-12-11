using UCU.Core.Ec.Generated;
using UCU.Core.Power;

namespace UCU.Core.Ec
{
    /// <summary>
    /// Tells the battery, the barrel adapter and a USB-C charger apart from two EC bytes:
    /// the power-source register's AC bit, and the low bits of the USB-C power register.
    ///
    /// The USB-C bits are probe evidence from one chassis (see the registry). A model that
    /// does not report them leaves them clear, and its line power reads as
    /// <see cref="PowerSourceKind.Ac"/>, which is what every model was before.
    /// </summary>
    public static class EcPowerSourceCodec
    {
        /// <summary>
        /// The source powering the machine. The barrel adapter wins when both chargers are in:
        /// the EC then runs on it (USB-C attached, not supplying).
        /// </summary>
        public static PowerSourceKind Classify(byte powerSourceRegister, byte usbCPowerRegister)
        {
            if (!EcWordCodec.IsAcPowered(powerSourceRegister))
                return PowerSourceKind.Battery;

            bool barrel = (usbCPowerRegister & EcVault.USB_C_POWER_BARREL_PRESENT) != 0;
            bool usbCSupplying = (usbCPowerRegister & EcVault.USB_C_POWER_USB_C_SUPPLYING) != 0;
            return usbCSupplying && !barrel ? PowerSourceKind.UsbC : PowerSourceKind.Ac;
        }
    }
}
