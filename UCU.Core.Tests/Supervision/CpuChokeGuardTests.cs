using UCU.Core.Supervision;

namespace UCU.Core.Tests.Supervision;

/// <summary>
/// The choke rule, one sample a second as the service takes them. The preset under test runs
/// 95 W and 85 °C and may go to 110 W and 95 °C.
/// </summary>
public sealed class CpuChokeGuardTests
{
    private static readonly CpuChokeOptions Options = new(
        ClockMhz: 1500, StepWatts: 5, StepCelsius: 5, StepFanPercent: 10, MaxFanPercent: 30, FanFirst: false,
        StepTime: TimeSpan.FromSeconds(5), HoldTime: TimeSpan.FromSeconds(30));

    private static readonly CpuLoadSample Fine = new(4000, 30, 84, 90);
    private static readonly CpuLoadSample TooHot = new(603, 30, 89, 20);
    private static readonly CpuLoadSample OutOfPower = new(900, 90, 70, 94);

    private readonly CpuChokeGuard _guard = new(95, 85, maxSustainedWatts: 110, maxTjMaxCelsius: 95);
    private DateTime _now = new(2027, 1, 2);

    private CpuRelief After(int seconds, CpuLoadSample sample, CpuChokeOptions? options = null)
    {
        for (int i = 0; i < seconds; i++)
        {
            _now = _now.AddSeconds(1);
            _guard.Advance(sample, options ?? Options, _now);
        }

        return _guard.Current;
    }

    [Fact]
    public void AHotChoke_RaisesTjMaxToItsMaximum_ThenTheFan_AndGoesBackInReverse()
    {
        CpuLoadSample veryHot = TooHot with { TemperatureCelsius = 99 };
        Assert.Equal(new CpuRelief(95, 85), After(5, veryHot));
        Assert.Equal(new CpuRelief(95, 90), After(1, veryHot));
        Assert.Equal(new CpuRelief(95, 95), After(5, veryHot));
        Assert.Equal(new CpuRelief(95, 95, 10), After(5, veryHot));
        Assert.Equal(new CpuRelief(95, 95, 30), After(60, veryHot));

        After(60, Fine);
        Assert.Equal(new CpuRelief(95, 85), After(30, Fine));
    }

    [Fact]
    public void WithTheFanFirst_TjMaxWaitsUntilTheFanHasNoMoreRoom()
    {
        CpuChokeOptions fanFirst = Options with { FanFirst = true, MaxFanPercent = 15 };
        Assert.Equal(new CpuRelief(95, 85, 10), After(6, TooHot, fanFirst));
        Assert.Equal(new CpuRelief(95, 85, 15), After(5, TooHot, fanFirst));
        Assert.Equal(new CpuRelief(95, 90, 15), After(5, TooHot, fanFirst));

        Assert.Equal(new CpuRelief(95, 85, 15), After(30, Fine, fanFirst));
        Assert.Equal(new CpuRelief(95, 85, 5), After(5, Fine, fanFirst));
        Assert.Equal(new CpuRelief(95, 85), After(5, Fine, fanFirst));
    }

    [Fact]
    public void APowerChoke_RaisesThePowerOnly()
    {
        Assert.Equal(new CpuRelief(100, 85), After(6, OutOfPower));
    }

    [Theory]
    [InlineData(4000, 90, 85, 95)] // at both limits, but running: normal under load
    [InlineData(600, 3, 85, 20)]   // next to idle
    [InlineData(600, 30, 70, 20)]  // slow, but at no limit: something else holds it
    [InlineData(0, 30, 89, 20)]    // no clock reading
    public void WhatIsNoChoke_ChangesNothing(int clock, int load, int temperature, int power)
    {
        After(60, new CpuLoadSample(clock, load, temperature, power));
        Assert.False(_guard.IsRaised);
    }

    [Fact]
    public void OnceTheClockHasHeld_ItStepsBackToNormal()
    {
        After(6, TooHot);
        After(5, TooHot with { TemperatureCelsius = 91 });
        Assert.Equal(new CpuRelief(95, 95), After(29, Fine));
        Assert.Equal(new CpuRelief(95, 90), After(1, Fine));
        Assert.Equal(new CpuRelief(95, 85), After(5, Fine));
        Assert.False(_guard.IsRaised);
    }

    [Fact]
    public void AStepDownThatChokesAgain_IsUndoneAtOnce_AndTheNextTryWaitsTwiceAsLong()
    {
        After(6, TooHot);
        Assert.Equal(new CpuRelief(95, 85), After(30, Fine));

        Assert.Equal(new CpuRelief(95, 90), After(1, TooHot));
        Assert.Equal(new CpuRelief(95, 90), After(59, Fine));
        Assert.Equal(new CpuRelief(95, 85), After(1, Fine));
    }

    [Fact]
    public void WithoutRoomAboveTheLimits_OnlyTheFanHelps()
    {
        var guard = new CpuChokeGuard(95, 85, maxSustainedWatts: 0, maxTjMaxCelsius: 0);
        for (int i = 0; i < 6; i++)
            guard.Advance(TooHot, Options, _now.AddSeconds(i));

        Assert.Equal(new CpuRelief(95, 85, 10), guard.Current);
    }
}
