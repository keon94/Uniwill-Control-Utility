using System.IO.MemoryMappedFiles;
using System.Text;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Services.Performance;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>The limit reason, hotspot and HWiNFO64 rows: each shows only while its reading is there.</summary>
public sealed class OverlayExtraMetricsTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OverlayMetrics ExtrasOnly = new()
    {
        ShowCpuRow = false, ShowRamRow = false, ShowGpuRow = false, ShowVramRow = false,
        ShowFpsCurrent = false, ShowFpsOnePercentLow = false, ShowFpsPointOnePercentLow = false,
        ShowGpuHotSpot = true, ShowGpuLimit = true, ShowCpuVrm = true, ShowCpuCurrent = true, ShowGpuCurrent = true,
        ShowCpuVoltage = true, ShowGpuVoltage = true, ShowCpuFanRpm = true, ShowGpuFanRpm = true,
    };

    [Theory]
    [InlineData(0x0UL, "None")]
    [InlineData(0x400UL, "VRel")]
    [InlineData(0x404UL, "Pwr VRel")]
    [InlineData(0x48UL, "Thrm")]
    [InlineData(0x8UL, "HW")]
    [InlineData(0x112UL, "None")]
    public void TheDriversReasons_ReadLikeGpuZ(ulong reasons, string text) =>
        Assert.Equal(text, GpuLimitsExtensions.FromNvml(reasons).ToShortText());

    [Fact]
    public void AReadingThatIsNotThere_HasNoRow()
    {
        Assert.Null(RtssOsdFormatter.Build(new HardwareMetricsSnapshot(), FpsMetricsSnapshot.Empty, ExtrasOnly));

        var hardware = new HardwareMetricsSnapshot { GpuLimits = GpuLimits.Power };
        string withoutHwInfo = RtssOsdFormatter.Build(hardware, FpsMetricsSnapshot.Empty, ExtrasOnly)!;
        Assert.DoesNotContain("HOT", withoutHwInfo);
        Assert.Contains("Pwr", withoutHwInfo);
        Assert.DoesNotContain("VRM", withoutHwInfo);
        Assert.DoesNotContain("AMP", withoutHwInfo);
        Assert.DoesNotContain("VOLT", withoutHwInfo);
        Assert.DoesNotContain("FAN", withoutHwInfo);
        Assert.DoesNotContain("FAN", RtssOsdFormatter.Build(hardware with { CpuFanRpm = -1, GpuFanRpm = -1 }, FpsMetricsSnapshot.Empty, ExtrasOnly));
        Assert.Contains("1850", RtssOsdFormatter.Build(hardware with { GpuFanRpm = 1850 }, FpsMetricsSnapshot.Empty, ExtrasOnly));
        Assert.Contains("1.015", RtssOsdFormatter.Build(hardware with { GpuVoltage = 1.015 }, FpsMetricsSnapshot.Empty, ExtrasOnly));

        string gpuOnly = RtssOsdFormatter.Build(hardware, FpsMetricsSnapshot.Empty, ExtrasOnly, hwInfo: new HwInfoMetrics { GpuInputCurrent = 12.24 })!;
        Assert.Contains("12.2", gpuOnly);
        Assert.DoesNotContain("VRM", gpuOnly);
    }

    [Fact]
    public void ThePresetsName_ShowsWithoutBecomingATag()
    {
        string text = RtssOsdFormatter.Build(new HardwareMetricsSnapshot(), FpsMetricsSnapshot.Empty, ExtrasOnly with { ShowPreset = true },
            preset: new OverlayManagerService.PresetSnapshot("Turbo <S=0>", CoolingVariant.Water))!;
        Assert.Contains("Turbo  S=0 ", text);
        Assert.Contains("Water", text);
    }

    [Fact]
    public void HwInfo_GivesTheHottestCpuVrm_AndTheGpusInputCurrentFromPowerAndVoltage()
    {
        HwInfoMetrics metrics = Parse(0x53695748, Now)!;

        Assert.Equal(66, metrics.CpuVrmTemperature);
        Assert.Equal(1.149, metrics.CpuVoltage);
        Assert.Equal(15, metrics.CpuCurrent);
        Assert.Equal(50, metrics.CpuPeakCurrent);
        Assert.Equal(61, metrics.GpuHotSpotTemperature);
        Assert.Equal(12, metrics.GpuInputCurrent, 3);
    }

    [Fact]
    public void HwInfo_SwitchedOffOrStopped_GivesNothing()
    {
        Assert.Null(Parse(0x44414544, Now));
        Assert.Null(Parse(0x53695748, Now.AddMinutes(-5)));
    }

    private static HwInfoMetrics? Parse(uint signature, DateTime polledUtc)
    {
        (uint Type, string Label, double Value)[] readings =
        [
            (1, "CPU VDDCR_SOC VRM (SVI3 TFN)", 65),
            (1, "CPU VDDCR_VDD VRM (SVI3 TFN)", 66),
            (1, "GPU VRM Temperature", 90),
            (1, "GPU Hot Spot Temperature", 61),
            (2, "Core 0 VID", 0.65),
            (2, "CPU VDDCR_VDD Voltage (SVI3 TFN)", 1.149),
            (2, "CPU VDDCR_SOC Voltage (SVI3 TFN)", 0.886),
            (4, "CPU Core Current (SVI3 TFN)", 15),
            (4, "CPU EDC", 50),
            (2, "GPU 12VHPWR Voltage", 20),
            (5, "GPU 12VHPWR Power", 240),
        ];

        const int start = 64, size = 460;
        using MemoryMappedFile file = MemoryMappedFile.CreateNew(null, start + readings.Length * size);
        using MemoryMappedViewAccessor view = file.CreateViewAccessor();
        view.Write(0, signature);
        view.Write(12, new DateTimeOffset(polledUtc).ToUnixTimeSeconds());
        view.Write(32, (uint)start);
        view.Write(36, (uint)size);
        view.Write(40, (uint)readings.Length);
        for (int i = 0; i < readings.Length; i++)
        {
            long at = start + i * size;
            byte[] label = Encoding.Latin1.GetBytes(readings[i].Label);
            view.Write(at, readings[i].Type);
            view.WriteArray(at + 12, label, 0, label.Length);
            view.Write(at + 284, readings[i].Value);
        }

        return HwInfoReader.Parse(view, Now);
    }
}
