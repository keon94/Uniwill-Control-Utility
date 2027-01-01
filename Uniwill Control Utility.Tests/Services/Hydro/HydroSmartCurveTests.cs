using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services.Hydro;

namespace Uniwill_Control_Utility.Tests.Services.Hydro;

public sealed class HydroSmartCurveTests
{
    [Fact]
    public void Evaluate_InterpolatesTheFanAndHoldsThePumpUntilTheNextPoint()
    {
        var curve = new List<HydroCurvePoint>
        {
            new(60, 30, PumpVoltage.V7),
            new(65, 50, PumpVoltage.V11),
        };

        var target = HydroSmartCurve.Evaluate(curve, 62.5);

        Assert.Equal(40, target.FanPercent);
        Assert.Equal(PumpVoltage.V7, target.Pump);
    }

    [Theory]
    [InlineData(10, 25)]
    [InlineData(120, 75)]
    public void Evaluate_OutsideTheCurveUsesItsEndPoints(double tempC, int fan)
    {
        var curve = new List<HydroCurvePoint> { new(30, 25, PumpVoltage.V7), new(100, 75, PumpVoltage.V11) };
        Assert.Equal(fan, HydroSmartCurve.Evaluate(curve, tempC).FanPercent);
    }

    [Fact]
    public void Normalize_FillsTheGridAndClampsOutOfRangeFans()
    {
        var sparse = new List<HydroCurvePoint>
        {
            new(40, 20, PumpVoltage.V7),
            new(90, 140, PumpVoltage.V11),
        };

        var curve = HydroSmartCurve.Normalize(sparse)!;

        Assert.Equal(HydroSmartCurve.GridTemperatures(), curve.Select(p => p.TempC));
        Assert.Equal(20, curve.Single(p => p.TempC == 30).FanPercent);
        Assert.Equal(100, curve.Single(p => p.TempC == 100).FanPercent);
    }

    [Fact]
    public void Target_ZeroPercentIsFanOff()
    {
        Assert.Equal(FanSpeed.Off, new HydroCoolingTarget(0, PumpVoltage.V7).Fan);
        Assert.Equal(37, (int)new HydroCoolingTarget(37, PumpVoltage.V7).Fan);
    }
}
