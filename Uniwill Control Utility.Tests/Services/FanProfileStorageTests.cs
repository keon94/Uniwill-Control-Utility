using Newtonsoft.Json.Linq;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The Fan Control page keeps an Air and a Water fan profile in one file: Air at the top
/// level, where builds before the split read it, and Water in a "Water" object.
/// </summary>
public sealed class FanProfileStorageTests
{
    private const string LegacyFile = """
        { "UnifiedMode": true, "UnifiedPreset": "Custom", "UnifiedDuties": [0,25,30,35,42,50,65,94,100,100,100],
          "EcSmartFanMode": false, "EcSmartFanTempSource": "max" }
        """;

    [Fact]
    public void AFileFromBeforeTheSplit_IsTheAirProfile_AndWaterStartsAsItsCopy()
    {
        FanControlSettings air = FanControlSettingsService.Parse(LegacyFile, CoolingVariant.Air);
        FanControlSettings water = FanControlSettingsService.Parse(LegacyFile, CoolingVariant.Water);

        Assert.Equal(CoolingVariant.Air, air.Cooling);
        Assert.Equal(CoolingVariant.Water, water.Cooling);
        Assert.Equal("Custom", water.UnifiedPreset);
        Assert.Equal(94, air.CurveOf("Custom").Duties[7]);
        Assert.Equal(air.CurveOf("Custom").Duties, water.CurveOf("Custom").Duties);
    }

    [Fact]
    public void SavingOneProfile_KeepsTheOther()
    {
        FanControlSettings water = FanControlSettingsService.Parse(LegacyFile, CoolingVariant.Water);
        water.UnifiedPreset = "Silent";
        water.EcSmartFanMode = true;
        string afterWater = FanControlSettingsService.Merge(LegacyFile, water);

        FanControlSettings air = FanControlSettingsService.Parse(afterWater, CoolingVariant.Air);
        Assert.Equal("Custom", air.UnifiedPreset);
        Assert.False(air.EcSmartFanMode);

        air.UnifiedPreset = "Performance";
        string afterAir = FanControlSettingsService.Merge(afterWater, air);

        Assert.Equal("Performance", JObject.Parse(afterAir)["UnifiedPreset"]!.Value<string>());
        FanControlSettings waterAgain = FanControlSettingsService.Parse(afterAir, CoolingVariant.Water);
        Assert.Equal("Silent", waterAgain.UnifiedPreset);
        Assert.True(waterAgain.EcSmartFanMode);
        Assert.Null(JObject.Parse(afterAir)["Cooling"]);
    }

    [Fact]
    public void TheOldCustomSlots_BecomeNamedCurves_OnceAndForAll()
    {
        const string file = """
            { "UnifiedMode": false, "UnifiedPreset": "Custom", "UnifiedDuties": [0,25,30,35,42,50,65,94,100,100,100],
              "CpuPreset": "Custom", "CpuDuties": [0,30,30,30,40,50,60,70,80,90,100],
              "GpuPreset": "Silent", "GpuDuties": [0,25,30,35,42,50,65,94,100,100,100] }
            """;
        FanControlSettings air = FanControlSettingsService.Parse(file, CoolingVariant.Air);

        Assert.Equal(new[] { "Custom", "Custom 2" }, air.CustomCurves.Select(c => c.Name));
        Assert.Equal("Custom", air.UnifiedPreset);
        Assert.Equal("Custom 2", air.CpuPreset);
        Assert.Equal("Silent", air.GpuPreset);
        Assert.Equal(70, air.ActiveCurves().Cpu.Duties[7]);

        string saved = FanControlSettingsService.Merge(file, air);
        Assert.Null(JObject.Parse(saved)["UnifiedDuties"]);
        Assert.Equal(2, FanControlSettingsService.Parse(saved, CoolingVariant.Air).CustomCurves.Count);
    }

    [Fact]
    public void DeletingACurve_ReturnsThePickersThatHadItToBalanced()
    {
        FanControlSettings air = FanControlSettingsService.Parse(LegacyFile, CoolingVariant.Air);
        air.CustomCurves.Add(new CustomFanCurve("Night", EcFanCurve.CreateSilent().Duties));
        air.CpuPreset = "Night";

        air.RemoveCustomCurve("Night");

        Assert.Equal("Balanced", air.CpuPreset);
        Assert.Equal("Custom", air.UnifiedPreset);
    }
}
