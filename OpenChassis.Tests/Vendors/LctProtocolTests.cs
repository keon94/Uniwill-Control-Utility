using OpenChassis.Platform.Devices;
using OpenChassis.Vendors.Uniwill.Devices.Lct;

namespace OpenChassis.Tests.Vendors;

/// <summary>The exact bytes the LCT coolers get.</summary>
public sealed class LctProtocolTests
{
    public static TheoryData<byte[], string> Frames => new()
    {
        { LctProtocol.Pump(PumpVoltage.Off), "FE1C0000000000EF" },
        { LctProtocol.Pump(PumpVoltage.V7), "FE1C013C020000EF" },
        { LctProtocol.Pump(PumpVoltage.V8, duty: 100), "FE1C0164030000EF" },
        { LctProtocol.Pump(PumpVoltage.V11), "FE1C013C000000EF" },
        { LctProtocol.Fan(FanSpeed.Off), "FE1B0000000000EF" },
        { LctProtocol.Fan((FanSpeed)42), "FE1B012A000000EF" },
        { LctProtocol.Light(RgbState.Off, RgbColor.Blue), "FE1E0000000000EF" },
        { LctProtocol.Light(RgbState.Static, RgbColor.Red), "FE1E01FF000000EF" },
        { LctProtocol.Light(RgbState.BreatheColor, RgbColor.Green), "FE1E0100FF0003EF" },
        { LctProtocol.Sleep(), "FE190001000000EF" },
        { LctProtocol.Filling(true), "FE190104500000EF" },
        { LctProtocol.Filling(false), "FE190004000000EF" },
        { LctProtocol.QueryMeter(), "FE320000000000EF" },
        { LctProtocol.QueryFirmware(), "7377" },
    };

    [Theory]
    [MemberData(nameof(Frames))]
    public void CommandsAreTheCoolersFrames(byte[] frame, string expected) =>
        Assert.Equal(expected, Convert.ToHexString(frame));
}