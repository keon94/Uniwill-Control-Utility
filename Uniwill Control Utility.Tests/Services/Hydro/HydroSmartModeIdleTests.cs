using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services.Hydro;

namespace Uniwill_Control_Utility.Tests.Services.Hydro;

/// <summary>
/// Smart Mode at a real idle with the default settings. Field, HYDROC-16 G2 (2026-12-10):
/// with the source on "max", the CPU's Tctl idles at 49.5–52 °C and the GPU at 37 °C, so
/// the temperature Smart Mode follows hovers right at the old 50 °C idle threshold. The
/// threshold design latched boost there; the curve must instead stay at its idle end
/// and settle, and must give boost back within one dwell period after a load.
///
/// Each tick runs what <c>HydroUIService</c> runs every 2 s: the max of CPU and GPU,
/// the 0.5 EWMA, the gate, then the curve.
/// </summary>
public sealed class HydroSmartModeIdleTests
{
    private const double IdleGpuC = 37;
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(2);
    private static readonly DateTime T0 = new(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc);

    // The CPU idle seen in the field: wandering inside 49.5–52 °C.
    private static readonly double[] IdleCpuC = { 49.5, 51.0, 52.0, 50.25, 49.75, 51.5, 52.0, 50.0 };

    private readonly WaterCoolerSettings _settings = DefaultSettings();
    private readonly HydroTemperatureGate _gate = new();
    private double _filteredC;
    private DateTime _now = T0;

    [Fact]
    public void AnIdleHoveringAtTheOldThreshold_RunsTheIdleEndOfTheCurve_AndSettles()
    {
        Seed(IdleCpuC[0]);
        var targets = RunIdle(TimeSpan.FromMinutes(10));

        Assert.All(targets, t => Assert.Equal(PumpVoltage.V7, t.Pump));
        Assert.All(targets, t => Assert.Equal(20, t.FanPercent));

        // Settled: after the first minute the fan stops chasing the wander.
        int changes = targets.Skip(30).Zip(targets.Skip(31), (a, b) => a.FanPercent != b.FanPercent).Count(c => c);
        Assert.True(changes <= 2, $"The fan changed {changes} times at a steady idle.");
    }

    [Fact]
    public void AfterALoad_TheCoolerReturnsToIdleWithinADwellPeriod()
    {
        Seed(85);
        for (int i = 0; i < 60; i++)
            Step(cpuC: 85, gpuC: 78);
        Assert.Equal(PumpVoltage.V11, Step(cpuC: 85, gpuC: 78).Pump);

        var afterLoad = RunIdle(TimeSpan.FromSeconds(_settings.SmartModeDwellSeconds + 10));

        var last = afterLoad[^1];
        Assert.Equal(PumpVoltage.V7, last.Pump);
        Assert.Equal(20, last.FanPercent);
    }

    private List<HydroCoolingTarget> RunIdle(TimeSpan duration)
    {
        var targets = new List<HydroCoolingTarget>();
        for (int i = 0; i < duration / Tick; i++)
            targets.Add(Step(IdleCpuC[i % IdleCpuC.Length], IdleGpuC));
        return targets;
    }

    private void Seed(double cpuC) => _filteredC = Math.Max(cpuC, IdleGpuC);

    private HydroCoolingTarget Step(double cpuC, double gpuC)
    {
        _now += Tick;
        _filteredC = _filteredC * 0.5 + Math.Max(cpuC, gpuC) * 0.5;
        double actingOnC = _gate.Update(_filteredC, _now, _settings.SmartModeHysteresis,
            TimeSpan.FromSeconds(_settings.SmartModeDwellSeconds));
        return HydroSmartCurve.Evaluate(_settings.GetSmartModeCurve(), actingOnC);
    }

    private static WaterCoolerSettings DefaultSettings()
    {
        var settings = new WaterCoolerSettings();
        settings.EnsureSmartModeCurve();
        return settings;
    }
}
