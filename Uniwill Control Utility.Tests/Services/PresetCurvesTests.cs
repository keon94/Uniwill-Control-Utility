using System.Text.Json;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Services.Hydro;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>A preset names a fan and a cooling curve; applying it selects them on their pages.</summary>
public sealed class PresetCurvesTests
{
    private static FanControlSettings SplitFans() => new()
    {
        CpuPreset = "Silent",
        CustomCurves = { new CustomFanCurve("Quiet", new int[EcFanCurve.ZoneCount]) },
    };

    [Fact]
    public void AHalf_KeepsItsCurveNames_AndNamesNoneByDefault()
    {
        var half = new CustomPreset { FanCurveProfile = "Quiet", CoolingCurveProfile = "Pump" };
        CustomPreset read = JsonSerializer.Deserialize<CustomPreset>(JsonSerializer.Serialize(half))!;

        Assert.Equal(("Quiet", "Pump"), (read.FanCurveProfile, read.CoolingCurveProfile));
        Assert.Null(JsonSerializer.Deserialize<CustomPreset>("{}")!.FanCurveProfile);
    }

    [Theory]
    [InlineData("Quiet")]
    [InlineData("Full Speed")]
    public void AFanCurve_RunsOnBothFans(string name)
    {
        FanControlSettings settings = SplitFans();

        Assert.True(PresetCurves.SelectFanCurve(settings, name));
        Assert.Equal((true, name), (settings.UnifiedMode, settings.UnifiedPreset));
        Assert.False(PresetCurves.SelectFanCurve(settings, name));
    }

    [Fact]
    public void WhenAGamesPresetEnds_ThePageRunsTheUsersCurveAgain()
    {
        FanControlSettings user = SplitFans(), now = SplitFans();
        PresetCurves.SelectFanCurve(now, "Quiet");

        Assert.True(PresetCurves.RestoreFanCurve(now, user));
        Assert.Equal((user.UnifiedMode, user.UnifiedPreset), (now.UnifiedMode, now.UnifiedPreset));
        Assert.False(PresetCurves.RestoreFanCurve(now, user));
    }

    [Fact]
    public void ARenamedCurve_StaysSelectedWhereverItWas()
    {
        var fans = new FanControlSettings
        {
            UnifiedPreset = "Quiet",
            CpuPreset = "Silent",
            GpuPreset = "Quiet",
            CustomCurves = { new CustomFanCurve("Quiet", new int[EcFanCurve.ZoneCount]) },
        };
        var pump = new WaterCoolerSettings();
        pump.AddSmartModeCurve("Pump", HydroSmartCurve.CreateDefault());

        fans.RenameCustomCurve("Quiet", "Night");
        pump.RenameSmartModeCurve("Pump", "Night");

        Assert.Equal(("Night", "Silent", "Night"), (fans.UnifiedPreset, fans.CpuPreset, fans.GpuPreset));
        Assert.False(fans.HasCurve("Quiet"));
        Assert.Equal("Night", pump.SmartModeCurveProfile);
        Assert.True(pump.HasSmartModeCurve("Night"));
    }

    [Fact]
    public void ADeletedCurve_LeavesThePagesAlone()
    {
        FanControlSettings fans = SplitFans();
        var pump = new WaterCoolerSettings();
        pump.AddSmartModeCurve("Pump", HydroSmartCurve.CreateDefault());

        Assert.False(PresetCurves.SelectFanCurve(fans, "Gone"));
        Assert.False(PresetCurves.SelectCoolingCurve(pump, "Gone", turnSmartModeOn: true));
        Assert.False(fans.UnifiedMode);
        Assert.Equal(("Pump", false), (pump.SmartModeCurveProfile, pump.SmartModeEnabled));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACoolingCurve_TurnsSmartModeOn_UnlessAGameHoldsThePump(bool turnOn)
    {
        var pump = new WaterCoolerSettings { SmartModeEnabled = false };
        pump.AddSmartModeCurve("Pump", HydroSmartCurve.CreateDefault());

        Assert.True(PresetCurves.SelectCoolingCurve(pump, WaterCoolerSettings.DefaultCurveProfile, turnOn));
        Assert.Equal((WaterCoolerSettings.DefaultCurveProfile, turnOn), (pump.SmartModeCurveProfile, pump.SmartModeEnabled));
    }
}