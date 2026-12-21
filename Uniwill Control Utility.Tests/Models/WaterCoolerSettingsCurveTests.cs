using Newtonsoft.Json;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services.Hydro;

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
        var edited = settings.GetSmartModeCurve().ToList();
        edited[0] = new HydroCurvePoint(30, 37, PumpVoltage.V7);
        settings.EditSmartModeCurve(edited);
        settings.SmartModeHysteresis = 8;

        var reloaded = Load(JsonConvert.SerializeObject(settings));

        Assert.Equal(37, reloaded.SmartModeCurve![0].FanPercent);
        Assert.Equal(8, reloaded.SmartModeHysteresis);
        Assert.Equal("Custom", reloaded.SmartModeCurveProfile);
    }

    [Fact]
    public void ANewInstallStartsOnTheDefaultCurve_WhichEditsLeaveAlone()
    {
        var settings = Load("{}");

        settings.EditSmartModeCurve(new List<HydroCurvePoint> { new(30, 99, PumpVoltage.V11) });

        Assert.Equal(WaterCoolerSettings.DefaultCurveProfile, settings.SmartModeCurveProfile);
        Assert.Empty(settings.SmartModeCurveProfiles);
        Assert.True(HydroSmartCurve.AreEqual(HydroSmartCurve.CreateDefault(), settings.GetSmartModeCurve()));
    }

    [Fact]
    public void DeletingTheRunningProfileReturnsToDefault_AndTheOthersStay()
    {
        var settings = Load(PreCurveFile);
        settings.AddSmartModeCurve("Night", HydroSmartCurve.CreateDefault());

        settings.RemoveSmartModeCurve("Night");

        Assert.Equal(WaterCoolerSettings.DefaultCurveProfile, settings.SmartModeCurveProfile);
        Assert.Equal("Custom", Assert.Single(settings.SmartModeCurveProfiles).Name);
    }

    private static WaterCoolerSettings Load(string json)
    {
        var settings = JsonConvert.DeserializeObject<WaterCoolerSettings>(json)!;
        settings.MigrateLegacySettings();
        settings.EnsureSmartModeCurve();
        return settings;
    }

    [Fact]
    public void PageSettings_ADraftChangesNothingUntilItIsTakenOver()
    {
        var settings = new WaterCoolerSettings { AutoConnect = true, LastDeviceAddress = "AA" };
        settings.AddSmartModeCurve("Mine", HydroSmartCurve.CreateDefault());

        WaterCoolerSettings draft = settings.CopyPageSettings();
        Assert.True(draft.HasSamePageSettings(settings));

        draft.RenameSmartModeCurve("Mine", "Yours");
        draft.EditSmartModeCurve(new List<HydroCurvePoint> { new(30, 99, PumpVoltage.V11) });
        Assert.False(draft.HasSamePageSettings(settings));
        Assert.True(settings.HasSmartModeCurve("Mine"));
        Assert.True(HydroSmartCurve.AreEqual(HydroSmartCurve.CreateDefault(), settings.GetSmartModeCurve()));

        settings.TakePageSettings(draft);
        Assert.True(draft.HasSamePageSettings(settings));
        Assert.Equal("Yours", settings.SmartModeCurveProfile);
        Assert.Equal(99, settings.GetSmartModeCurve()[0].FanPercent);
        Assert.True(settings.AutoConnect);
        Assert.Equal("AA", settings.LastDeviceAddress);
    }
}
