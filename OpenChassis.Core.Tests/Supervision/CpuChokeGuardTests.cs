using OpenChassis.Core.Supervision;

namespace OpenChassis.Core.Tests.Supervision;

/// <summary>
/// The choke rule, one sample a second as the service takes them. The preset under test runs
/// 95 W and 85 °C and may go to 110 W and 95 °C.
/// </summary>
public sealed class CpuChokeGuardTests
{
    private static readonly CpuChokeOptions Options = new(
        ClockMhz: 1500, StepWatts: 5, StepCelsius: 5, StepFanPercent: 10, MaxFanPercent: 30, FanFirst: false,
        StepTime: TimeSpan.FromSeconds(5), HoldTime: TimeSpan.FromSeconds(30), LongestHoldFactor: 4);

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
        Assert.Equal(new CpuRelief(95, 85), After(2, veryHot));
        Assert.Equal(new CpuRelief(95, 90), After(1, veryHot)); // choked for most of 5 s
        Assert.Equal(new CpuRelief(95, 95), After(5, veryHot));
        Assert.Equal(new CpuRelief(95, 95, 10), After(5, veryHot));
        Assert.Equal(new CpuRelief(95, 95, 30), After(60, veryHot));

        // However long ago the last raise was, the hold time starts with the healthy clock.
        Assert.Equal(new CpuRelief(95, 95, 30), After(30, Fine));
        Assert.Equal(new CpuRelief(95, 95, 20), After(2, Fine));
        Assert.Equal(new CpuRelief(95, 95), After(10, Fine));
        Assert.Equal(new CpuRelief(95, 85), After(10, Fine));
    }

    [Fact]
    public void WithTheFanFirst_TjMaxWaitsUntilTheFanHasNoMoreRoom()
    {
        CpuChokeOptions fanFirst = Options with { FanFirst = true, MaxFanPercent = 15 };
        Assert.Equal(new CpuRelief(95, 85, 10), After(3, TooHot, fanFirst));
        Assert.Equal(new CpuRelief(95, 85, 15), After(5, TooHot, fanFirst));
        Assert.Equal(new CpuRelief(95, 90, 15), After(5, TooHot, fanFirst));

        Assert.Equal(new CpuRelief(95, 85, 15), After(32, Fine, fanFirst));
        Assert.Equal(new CpuRelief(95, 85, 5), After(5, Fine, fanFirst));
        Assert.Equal(new CpuRelief(95, 85), After(5, Fine, fanFirst));
    }

    [Fact]
    public void APowerChoke_RaisesThePowerOnly()
    {
        Assert.Equal(new CpuRelief(100, 85), After(3, OutOfPower));
    }

    [Fact]
    public void AClockThatJumpsAround_IsJudgedByWhatItDoesMostOfTheTime()
    {
        for (int i = 0; i < 4; i++) // two seconds choked, one fine
        {
            After(2, TooHot);
            After(1, Fine);
        }
        Assert.True(_guard.IsRaised);
    }

    [Fact]
    public void ShortDips_NeitherRaiseAnything_NorKeepItRaised()
    {
        After(3, TooHot);
        CpuRelief raised = _guard.Current;
        for (int i = 0; i < 12; i++) // one second in five
        {
            After(4, Fine);
            Assert.True(After(1, TooHot).TjMaxCelsius <= raised.TjMaxCelsius);
        }
        Assert.False(_guard.IsRaised);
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
    public void TjMax_ComesBackWhileTheLoadKeepsTheCpuAtIt()
    {
        After(3, TooHot);
        CpuLoadSample atTheLimit = Fine with { TemperatureCelsius = 90 };
        Assert.Equal(new CpuRelief(95, 90), After(31, atTheLimit));
        Assert.Equal(new CpuRelief(95, 85), After(1, atTheLimit));
    }

    [Fact]
    public void WithAStepTimeOfOneSecond_OneSecondStillDecidesNothing()
    {
        CpuChokeOptions fast = Options with { StepCelsius = 1, StepTime = TimeSpan.FromSeconds(1) };
        CpuLoadSample veryHot = TooHot with { TemperatureCelsius = 99 };
        Assert.Equal(new CpuRelief(95, 85), After(1, veryHot, fast));
        Assert.Equal(new CpuRelief(95, 90), After(5, veryHot, fast)); // then one step a second

        Assert.Equal(new CpuRelief(95, 89), After(31, Fine, fast));
        Assert.Equal(new CpuRelief(95, 89), After(1, veryHot, fast)); // a dip on the way down
        Assert.Equal(new CpuRelief(95, 88), After(1, Fine, fast));
    }

    [Fact]
    public void AStepDownThatChokesAgain_IsUndone_AndTheNextTryWaitsTwiceAsLong_UpToTheLongestHold()
    {
        After(3, TooHot);
        foreach (int hold in new[] { 30, 60, 120, 120 })
        {
            Assert.Equal(new CpuRelief(95, 90), After(hold + 1, Fine));
            Assert.Equal(new CpuRelief(95, 85), After(1, Fine));
            Assert.Equal(new CpuRelief(95, 90), After(3, TooHot));
        }
    }

    [Fact]
    public void EveryMove_IsWhatTheOutlookSaidASecondBefore()
    {
        var phases = new List<CpuChokePhase?>();
        After(3, TooHot); // the first raise, which nothing can announce
        for (int second = 0; second < 90; second++)
        {
            (CpuRelief before, CpuChokeOutlook? outlook) = (_guard.Current, _guard.Outlook);
            if (phases.LastOrDefault() != outlook?.Phase)
                phases.Add(outlook?.Phase);

            CpuRelief after = After(1, second < 30 ? TooHot with { TemperatureCelsius = 99 } : Fine);
            if (after != before)
                Assert.Equal((after, TimeSpan.FromSeconds(1)), (outlook!.Next, outlook.DueIn));
        }

        Assert.Equal([CpuChokePhase.Throttling, CpuChokePhase.Stabilizing, CpuChokePhase.CoolingOff, null], phases);
    }

    [Fact]
    public void WithNoRoomLeft_TheOutlookStaysWhereItIs()
    {
        After(60, TooHot with { TemperatureCelsius = 99 });
        Assert.Equal(_guard.Current, _guard.Outlook?.Next);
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
