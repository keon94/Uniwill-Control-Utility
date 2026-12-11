using UCU.Core.Ec;
using UCU.Core.Power;

namespace UCU.Core.Tests.Ec;

public sealed class EcPowerSourceCodecTests
{
    // The byte pairs read on a HYDROC-16 G2 on 2026-12-10 (0x0490, 0x07CC).
    [Theory]
    [InlineData(0x0E, 0x80, PowerSourceKind.Battery)]
    [InlineData(0x0E, 0x90, PowerSourceKind.Battery)]   // USB-C attached, contract not settled
    [InlineData(0x07, 0x81, PowerSourceKind.Ac)]        // barrel adapter
    [InlineData(0x0F, 0x91, PowerSourceKind.Ac)]        // barrel adapter + USB-C: the adapter wins
    [InlineData(0x0F, 0x92, PowerSourceKind.UsbC)]      // USB-C alone
    [InlineData(0x07, 0x00, PowerSourceKind.Ac)]        // a model without the USB-C bits
    public void Classify_ReadsTheFieldStates(byte powerSource, byte usbCPower, PowerSourceKind expected)
    {
        Assert.Equal(expected, EcPowerSourceCodec.Classify(powerSource, usbCPower));
    }

    [Theory]
    [InlineData(0x92, false, 0x12)]   // USB-C alone: the charger bits stay
    [InlineData(0x11, true, 0x91)]
    [InlineData(0x81, true, 0x81)]    // already set: unchanged
    public void WithPerformancePriority_ChangesBit7Only(byte register, bool performance, byte expected)
    {
        Assert.Equal(expected, EcPowerSourceCodec.WithPerformancePriority(register, performance));
        Assert.Equal(performance, EcPowerSourceCodec.IsPerformancePriority(expected));
    }
}
