using System;
using System.Collections.Generic;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class CpuFrequencyRangeTests
{
    [Fact]
    public void SmbiosMaxSpeedIsReadFromTheProcessorRecordPastEarlierRecordsAndTheirStrings()
    {
        byte[] bios = Record(type: 0, length: 0x18, strings: "Vendor");
        byte[] processor = Record(type: 4, length: 0x2A, strings: "AMD Ryzen 9");
        BitConverter.GetBytes((ushort)5450).CopyTo(processor, 0x14);

        Assert.Equal(5450, CpuFrequencyRange.SmbiosMaxSpeedMhz(Table(bios, processor, Record(127, 4))));
        Assert.Equal(0, CpuFrequencyRange.SmbiosMaxSpeedMhz(Table(bios, Record(127, 4))));
        Assert.Equal(0, CpuFrequencyRange.SmbiosMaxSpeedMhz(Array.Empty<byte>()));
    }

    /// <summary>A record: its formatted area, then its strings and the double-zero end.</summary>
    private static byte[] Record(byte type, byte length, string strings = "")
    {
        var bytes = new List<byte>(new byte[length]) { [0] = type, [1] = length };
        if (strings.Length > 0)
        {
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(strings));
            bytes.Add(0);
        }
        else
        {
            bytes.Add(0);
        }
        bytes.Add(0);
        return bytes.ToArray();
    }

    /// <summary>The RawSMBIOSData header GetSystemFirmwareTable puts ahead of the records.</summary>
    [Fact]
    public void AFloor_IsTheMinimumStateThatHoldsIt_InPercentOfTheBaseClock()
    {
        var range = new CpuFrequencyRange(1475, 2500, 5450);

        Assert.Equal(CpuFrequencyRange.NoFloorPercent, range.MinimumStatePercent(0));
        Assert.Equal(64, range.MinimumStatePercent(1600));   // rounded up: 1,600 MHz is held
        Assert.Equal(100, range.MinimumStatePercent(2500));
        Assert.Equal(100, range.MinimumStatePercent(4000));  // Windows holds nothing above base
    }

    [Fact]
    public void ThePlansCurrentValues_AreTheLastTwoNumbersPowercfgPrints_InAnyLanguage()
    {
        const string output = """
            Power Setting GUID: 36687f9e-e3a5-4dbf-b1dc-15eb381c6863  (Préférence de performances)
              Paramètre minimal possible : 0x00000000
              Paramètre maximal possible : 0x00000064
              Paramètre CA actuel : 0x00000028
              Paramètre CC actuel : 0x00000050
            """;

        Assert.Equal((40, 80), Uniwill_Control_Utility.Scripts.WindowsProcessorPower.CurrentAcDc(output));
        Assert.Null(Uniwill_Control_Utility.Scripts.WindowsProcessorPower.CurrentAcDc("no values"));
    }

    private static byte[] Table(params byte[][] records)
    {
        var bytes = new List<byte>(new byte[8]);
        foreach (byte[] record in records)
            bytes.AddRange(record);
        return bytes.ToArray();
    }
}
