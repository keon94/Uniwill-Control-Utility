using Newtonsoft.Json.Linq;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The Fan Control page keeps an Air and a Water fan profile in one document: Air at the
/// top level and Water in a "Water" object.
/// </summary>
public sealed class FanProfileStorageTests
{
    private const string AirOnly = """
        { "UnifiedMode": true, "UnifiedPreset": "Custom",
          "CustomCurves": [ { "Name": "Custom", "Duties": [0,25,30,35,42,50,65,94,100,100,100] } ],
          "EcSmartFanMode": false, "EcSmartFanTempSource": "max" }
        """;

    [Fact]
    public void UntilWaterIsSaved_ItReadsAsACopyOfAir()
    {
        FanControlSettings air = FanControlSettingsService.Parse(AirOnly, CoolingVariant.Air);
        FanControlSettings water = FanControlSettingsService.Parse(AirOnly, CoolingVariant.Water);

        Assert.Equal(CoolingVariant.Air, air.Cooling);
        Assert.Equal(CoolingVariant.Water, water.Cooling);
        Assert.Equal("Custom", water.UnifiedPreset);
        Assert.Equal(94, air.CurveOf("Custom").Duties[7]);
        Assert.Equal(air.CurveOf("Custom").Duties, water.CurveOf("Custom").Duties);
    }
    [Fact]
    public void SavingOneProfile_KeepsTheOther()
    {
        FanControlSettings water = FanControlSettingsService.Parse(AirOnly, CoolingVariant.Water);
        water.UnifiedPreset = "Silent";
        water.EcSmartFanMode = true;
        string afterWater = FanControlSettingsService.Merge(AirOnly, water);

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
    public void ACurvesMaximum_IsStoredWithIt_AndNeverReadsBelowTheCurve()
    {
        FanControlSettings air = FanControlSettingsService.Parse(AirOnly, CoolingVariant.Air);
        Assert.Null(air.CurveOf("Custom").MaxDuties);

        air.StoreCustomCurve("Custom", EcFanCurve.FromDuties("", air.CurveOf("Custom").Duties, [0, 0, 0, 0, 0, 0, 80, 90, 100, 100, 100]));
        air = FanControlSettingsService.Parse(FanControlSettingsService.Merge(AirOnly, air), CoolingVariant.Air);

        Assert.Equal([0, 25, 30, 35, 42, 50, 80, 94, 100, 100, 100], air.CurveOf("Custom").MaxDuties!);
    }

    [Fact]
    public void DeletingACurve_ReturnsThePickersThatHadItToBalanced()
    {
        FanControlSettings air = FanControlSettingsService.Parse(AirOnly, CoolingVariant.Air);
        air.CustomCurves.Add(new CustomFanCurve("Night", EcFanCurve.CreateSilent().Duties));
        air.CpuPreset = "Night";

        air.RemoveCustomCurve("Night");

        Assert.Equal("Balanced", air.CpuPreset);
        Assert.Equal("Custom", air.UnifiedPreset);
    }
}
