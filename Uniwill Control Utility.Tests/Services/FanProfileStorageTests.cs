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
        Assert.Equal(air.UnifiedDuties, water.UnifiedDuties);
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
}
