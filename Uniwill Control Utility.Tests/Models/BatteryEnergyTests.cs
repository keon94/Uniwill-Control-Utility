using System;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Tests.Models;

public sealed class BatteryEnergyTests
{
    [Theory]
    [InlineData(50, -25, 100, 2.0)]  // empty in 2 h
    [InlineData(50, 60, 80, 0.5)]    // 30 Wh to the limit
    [InlineData(90, 20, 80, 0.5)]    // already past the limit: 10 Wh to full
    public void TimeLeft_RunsToEmptyOrToTheChargeTarget(double remaining, double watts, int limit, double hours)
    {
        TimeSpan left = new BatteryEnergy(remaining, FullWh: 100, watts).TimeLeft(limit)!.Value;

        Assert.Equal(hours, left.TotalHours, 3);
    }

    [Fact]
    public void TimeLeft_AtRest_IsUnknown() =>
        Assert.Null(new BatteryEnergy(99, 99, 0).TimeLeft(100));

    [Fact]
    public void SmoothedFrom_EvensOutLoadChanges_ButFollowsTheCharger()
    {
        var idle = new BatteryEnergy(50, 100, -20);

        Assert.Equal(-28, (idle with { Watts = -100 }).SmoothedFrom(idle).Watts, 3);
        Assert.Equal(90, (idle with { Watts = 90 }).SmoothedFrom(idle).Watts);
        Assert.Equal(-20, idle.SmoothedFrom(null).Watts);
    }
}