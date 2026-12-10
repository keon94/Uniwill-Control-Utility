using Newtonsoft.Json;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Tests.Models;

public sealed class WaterCoolerSettingsCurveTests
{
    private const string PreCurveFile = """
        {
          "smartModeEnabled": true,
          "smartModeTempSource": "max",
          "smartModeLowThreshold": 50,
          "smartModeHighThreshold": 80,
          "smartModeHysteresis": 10,
          "smartModeIdlePump": "V7",
          "smartModeBoostPump": "V11",
          "smartModeIdleFan": "Percent25",
          "smartModeBoostFan": "Percent75"
        }
        """;

    [Fact]
    public void APreCurveFileGetsACurveFromItsThresholdsAndTheDefaultHysteresis()
    {
        var settings = Load(PreCurveFile);

        Assert.NotNull(settings.SmartModeCurve);
        Assert.Equal(25, settings.SmartModeCurve!.First().FanPercent);
        Assert.Equal(75, settings.SmartModeCurve!.Last().FanPercent);
        Assert.Equal(WaterCoolerSettings.DefaultHysteresisC, settings.SmartModeHysteresis);
        Assert.Equal(WaterCoolerSettings.DefaultDwellSeconds, settings.SmartModeDwellSeconds);
    }

    [Fact]
    public void AStoredCurveAndHysteresisSurviveASaveAndReload()
    {
        var settings = Load(PreCurveFile);
        settings.SmartModeCurve![0].FanPercent = 37;
        settings.SmartModeHysteresis = 8;

        var reloaded = Load(JsonConvert.SerializeObject(settings));

        Assert.Equal(37, reloaded.SmartModeCurve![0].FanPercent);
        Assert.Equal(8, reloaded.SmartModeHysteresis);
    }

    private static WaterCoolerSettings Load(string json)
    {
        var settings = JsonConvert.DeserializeObject<WaterCoolerSettings>(json)!;
        settings.MigrateLegacySettings();
        settings.EnsureSmartModeCurve();
        return settings;
    }
}
