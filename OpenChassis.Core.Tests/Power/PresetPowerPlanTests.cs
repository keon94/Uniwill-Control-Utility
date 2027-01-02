using OpenChassis.Core.Power;

namespace OpenChassis.Core.Tests.Power;

/// <summary>
/// One power state per preset apply. The field case (2026-12-10 22:57): Turbo (Efficient),
/// 125/150 W with CO −40/−25, was applied for AC; its EC write read a battery line and
/// clamped to 40 W while the deep CO stayed live, and the machine hard-reset. The CO and
/// the limits must come from the same reading, and the clamp must never meet a deep CO.
/// </summary>
public sealed class PresetPowerPlanTests
{
    private const int Ceiling = 40; // BatteryPowerPolicy.AmdEnvelope.CpuWatts

    [Fact]
    public void OnAc_KeepsTheLimitsAndTheProfileCurve()
    {
        var plan = PresetPowerPlan.For(125, 150, onBattery: false, Ceiling);

        Assert.False(plan.UsesStockCurve);
        Assert.Equal((125, 150), (plan.Limits.Pl1, plan.Limits.Pl2));
    }

    [Fact]
    public void OnBattery_AnAcPresetPastTheEnvelope_IsClampedAndRunsTheStockCurve()
    {
        var plan = PresetPowerPlan.For(125, 150, onBattery: true, Ceiling);

        Assert.True(plan.Limits.Clamped);
        Assert.Equal((40, 40), (plan.Limits.Pl1, plan.Limits.Pl2));
        Assert.True(plan.UsesStockCurve);
    }

    [Fact]
    public void OnBattery_ABatteryPresetInsideTheEnvelope_KeepsItsOwnCurve()
    {
        // Office (Low Power): 35 W. Its limits stand as tuned, so its CO does too.
        var plan = PresetPowerPlan.For(35, 35, onBattery: true, Ceiling);

        Assert.False(plan.Limits.Clamped);
        Assert.False(plan.UsesStockCurve);
        Assert.Equal((35, 35), (plan.Limits.Pl1, plan.Limits.Pl2));
    }

    [Fact]
    public void Recheck_LineWentToBatteryAfterTheAcCurve_ClampsAndResetsTheCurveFirst()
    {
        var written = PresetPowerPlan.For(125, 150, onBattery: false, Ceiling);

        PresetPowerPlan forEc = written.Recheck(liveOnBattery: true);

        Assert.True(forEc.OnBattery);
        Assert.Equal((40, 40), (forEc.Limits.Pl1, forEc.Limits.Pl2));
        Assert.True(forEc.UsesStockCurve);
        Assert.True(written.MustResetCurveFor(forEc)); // the −40/−25 must go before the 40 W lands
    }

    [Fact]
    public void Recheck_LineCameBackToAc_NeverLoosensABatteryPlan()
    {
        var written = PresetPowerPlan.For(125, 150, onBattery: true, Ceiling);

        PresetPowerPlan forEc = written.Recheck(liveOnBattery: false);

        Assert.Same(written, forEc); // the stock curve is live; the newer change re-applies for AC
        Assert.False(written.MustResetCurveFor(forEc));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Recheck_SameState_ChangesNothing(bool writtenOnBattery, bool liveOnBattery)
    {
        var written = PresetPowerPlan.For(125, 150, writtenOnBattery, Ceiling);

        PresetPowerPlan forEc = written.Recheck(liveOnBattery);

        Assert.Same(written, forEc);
        Assert.False(written.MustResetCurveFor(forEc));
    }

    [Fact]
    public void Recheck_BatteryPresetInsideTheEnvelope_NeedsNoCurveReset()
    {
        var written = PresetPowerPlan.For(35, 35, onBattery: false, Ceiling);

        PresetPowerPlan forEc = written.Recheck(liveOnBattery: true);

        Assert.False(forEc.Limits.Clamped);
        Assert.False(written.MustResetCurveFor(forEc));
    }

    [Theory]
    [InlineData(125, 150)]
    [InlineData(145, 160)]
    [InlineData(41, 41)]
    [InlineData(40, 60)]
    [InlineData(35, 35)]
    [InlineData(20, 25)]
    public void Invariant_AClampedPlanNeverCarriesTheProfileCurve(int pl1, int pl2)
    {
        foreach (bool writtenOnBattery in new[] { false, true })
        foreach (bool liveOnBattery in new[] { false, true })
        {
            var written = PresetPowerPlan.For(pl1, pl2, writtenOnBattery, Ceiling);
            PresetPowerPlan forEc = written.Recheck(liveOnBattery);

            // Whatever reaches the EC: clamped means the stock curve is, or is about to be, live.
            if (forEc.Limits.Clamped)
                Assert.True(written.UsesStockCurve || written.MustResetCurveFor(forEc));
        }
    }
}
